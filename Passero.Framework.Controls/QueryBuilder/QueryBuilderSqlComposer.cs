#nullable enable
using System;
using System.Collections.Generic;
using Passero.Framework;

namespace Passero.Framework.Controls;

/// <summary>
/// Adds QueryBuilder predicates to an application-defined SELECT. Simple
/// SELECTs preserve the current direct WHERE composition; set operations
/// and aggregated results are filtered at the outer result boundary.
/// </summary>
internal static class QueryBuilderSqlComposer
{
    private readonly struct SqlWord
    {
        internal SqlWord(string text, int start)
        {
            Text = text;
            Start = start;
        }

        internal string Text { get; }
        internal int Start { get; }
    }

    internal static string ComposeWhere(string selectSql, string filterClause, ProviderFeatures features)
    {
        if (string.IsNullOrWhiteSpace(filterClause))
            return selectSql ?? string.Empty;

        if (string.IsNullOrWhiteSpace(selectSql))
            return filterClause.Trim(); // Standalone predicate-only QueryBuilder.

        if (features == null)
            throw new ArgumentNullException(nameof(features));

        string sql = selectSql.Trim();
        string predicate = filterClause.Trim();

        int semicolon;
        List<SqlWord> words = ReadTopLevelWords(sql, features.Dialect, out semicolon);

        if (words.Count == 0 || (words[0].Text != "SELECT" && words[0].Text != "WITH"))
            throw new NotSupportedException("QueryBuilder filtering requires a SELECT statement.");

        int mainSelect = -1;
        int selectCount = 0;
        bool hasSetOperation = false;
        bool filterResult = false;
        for (int i = 0; i < words.Count; i++)
        {
            string word = words[i].Text;
            if (word == "SELECT")
            {
                if (mainSelect < 0)
                    mainSelect = i;
                selectCount++;
            }
            if (word == "UNION" || word == "EXCEPT" || word == "INTERSECT")
            {
                hasSetOperation = true;
                filterResult = true;
            }
            if (word == "HAVING" || word == "WINDOW" || word == "QUALIFY"
                || (word == "GROUP" && NextIs(words, i, "BY")))
                filterResult = true;
            if (word == "FOR" || word == "OPTION")
                throw new NotSupportedException(
                    "Cannot relocate a vendor-specific trailing SQL clause: " + word);
        }

        if (mainSelect < 0)
            throw new NotSupportedException("Cannot locate the SELECT for QueryBuilder filtering.");

        if (selectCount > 1 && !hasSetOperation)
            throw new NotSupportedException("Unexpected multiple top-level SELECT statements.");

        if (filterResult)
            return ComposeOnBaseResult(
                sql, predicate, words, mainSelect, semicolon, features);

        int queryEnd = semicolon >= 0 ? semicolon : sql.Length;
        int suffixStart = queryEnd;
        int whereStart = -1;

        int mainFrom = -1;
        for (int i = mainSelect + 1; i < words.Count; i++)
        {
            if (words[i].Text == "FROM")
            {
                mainFrom = i;
                break;
            }
        }

        for (int i = mainSelect + 1; i < words.Count; i++)
        {
            SqlWord word = words[i];
            if (word.Text == "WHERE")
            {
                if (whereStart >= 0)
                    throw new NotSupportedException("Multiple top-level WHERE clauses.");
                whereStart = word.Start;
            }

            bool orderBy = word.Text == "ORDER" && NextIs(words, i, "BY");
            // A column named LIMIT/OFFSET before FROM is not a paging clause.
            bool pagination = (mainFrom < 0 || i > mainFrom)
                && IsPaginationKeyword(word.Text, features.Dialect);

            if ((orderBy || pagination) && word.Start < suffixStart)
                suffixStart = word.Start;
        }

        if (whereStart >= suffixStart)
            throw new NotSupportedException("Existing WHERE is after ORDER BY or pagination.");

        string suffix = sql.Substring(suffixStart).TrimStart();
        string composed;

        if (whereStart >= 0)
        {
            string current = sql.Substring(whereStart + 5, suffixStart - (whereStart + 5)).Trim();
            if (current.Length == 0)
                throw new NotSupportedException("Existing WHERE has no predicate.");

            // Parenthesize before AND to preserve the original OR precedence.
            composed = sql.Substring(0, whereStart)
                + "WHERE (" + current + ") AND (" + predicate + ")";
        }
        else
        {
            composed = sql.Substring(0, suffixStart).TrimEnd()
                + " WHERE (" + predicate + ")";
        }

        return suffix.Length == 0 ? composed : composed + " " + suffix;
    }

    /// <summary>
    /// UNION, GROUP BY and HAVING belong to the application's base query,
    /// not to the QueryBuilder. Apply the additional predicate to the columns
    /// projected by that query, leaving its inner SQL untouched.
    /// </summary>
    private static string ComposeOnBaseResult(
        string sql, string predicate, IReadOnlyList<SqlWord> words,
        int mainSelect, int semicolon, ProviderFeatures features)
    {
        int queryEnd = semicolon >= 0 ? semicolon : sql.Length;
        int start = words[mainSelect].Start;
        string prefix = sql.Substring(0, start); // CTEs remain at top level.
        string selectBody = sql.Substring(start, queryEnd - start).TrimEnd();

        int orderByIndex = -1;
        bool hasSetOperation = false;
        bool hasOuterPaging = false;
        for (int i = mainSelect + 1; i < words.Count; i++)
        {
            if (words[i].Text == "UNION" || words[i].Text == "EXCEPT"
                || words[i].Text == "INTERSECT")
                hasSetOperation = true;

            if (words[i].Text == "ORDER" && NextIs(words, i, "BY"))
                orderByIndex = words[i].Start;

            if (IsPaginationKeyword(words[i].Text, features.Dialect)
                && (orderByIndex < 0 || words[i].Start > orderByIndex))
                hasOuterPaging = true;
        }

        bool outerTop = !hasSetOperation && HasTopLevelTop(words, mainSelect);

        // An unpaged ORDER BY is not generally legal in a derived table on
        // SQL Server and cannot guarantee the ordering of the outer result.
        // Move it to the final SELECT; preserve ORDER BY inside when it
        // determines TOP/OFFSET/FETCH/LIMIT/ROWS selection.
        string outerOrder = string.Empty;
        if (orderByIndex >= 0 && !outerTop && !hasOuterPaging)
        {
            int orderOffset = orderByIndex - start;
            outerOrder = selectBody.Substring(orderOffset);
            selectBody = selectBody.Substring(0, orderOffset).TrimEnd();
        }

        string composed = prefix
            + "SELECT * FROM (" + selectBody + ") _qbe_result"
            + " WHERE (" + predicate + ")";
        if (outerOrder.Length != 0)
            composed += " " + outerOrder;

        return semicolon >= 0 ? composed + ";" : composed;
    }

    private static bool HasTopLevelTop(IReadOnlyList<SqlWord> words, int selectIndex)
    {
        int i = selectIndex + 1;
        if (i < words.Count && (words[i].Text == "DISTINCT"
            || words[i].Text == "ALL"))
            i++;
        return i < words.Count && words[i].Text == "TOP";
    }

    private static bool NextIs(IReadOnlyList<SqlWord> words, int index, string keyword)
    {
        return index + 1 < words.Count && words[index + 1].Text == keyword;
    }

    private static bool IsPaginationKeyword(string word, DbDialect dialect)
    {
        switch (dialect)
        {
            case DbDialect.SqlServer:
            case DbDialect.SqlServerCe:
                return word == "OFFSET" || word == "FETCH";
            case DbDialect.PostgreSql:
            case DbDialect.MySql:
            case DbDialect.MariaDb:
            case DbDialect.SQLite:
                return word == "LIMIT" || word == "OFFSET" || word == "FETCH";
            case DbDialect.Oracle:
            case DbDialect.DB2:
            case DbDialect.DB2i:
                return word == "OFFSET" || word == "FETCH";
            case DbDialect.Firebird:
                return word == "ROWS" || word == "OFFSET" || word == "FETCH";
            default:
                // ODBC/OLE DB does not identify the backing DBMS.
                return word == "LIMIT" || word == "OFFSET"
                    || word == "FETCH" || word == "ROWS";
        }
    }

    private static List<SqlWord> ReadTopLevelWords(
        string sql, DbDialect dialect, out int semicolon)
    {
        var words = new List<SqlWord>();
        int depth = 0;
        semicolon = -1;

        for (int i = 0; i < sql.Length;)
        {
            char ch = sql[i];
            char next = i + 1 < sql.Length ? sql[i + 1] : '\0';

            if ((ch == '-' && next == '-') || (ch == '/' && next == '*')
                || (ch == '#' && (dialect == DbDialect.MySql || dialect == DbDialect.MariaDb)))
                throw new NotSupportedException("SQL comments require a dialect parser.");

            if (ch == '\'' || ch == '"' || ch == (char)96 || ch == '[')
            {
                char closer = ch == '[' ? ']' : ch;
                bool backslashEscape = ch == '\''
                    && (dialect == DbDialect.MySql || dialect == DbDialect.MariaDb
                        || (dialect == DbDialect.PostgreSql && i > 0
                            && (sql[i - 1] == 'E' || sql[i - 1] == 'e')));
                i = SkipDelimited(sql, i, closer, backslashEscape);
                continue;
            }

            if (dialect == DbDialect.PostgreSql && ch == '$')
            {
                int end = i + 1;
                while (end < sql.Length && (char.IsLetterOrDigit(sql[end]) || sql[end] == '_'))
                    end++;
                if (end < sql.Length && sql[end] == '$')
                {
                    string tag = sql.Substring(i, end - i + 1);
                    int closing = sql.IndexOf(tag, end + 1, StringComparison.Ordinal);
                    if (closing < 0)
                        throw new NotSupportedException("Unterminated PostgreSQL dollar quote.");
                    i = closing + tag.Length;
                    continue;
                }
            }

            if (dialect == DbDialect.Oracle
                && (ch == 'q' || ch == 'Q') && next == '\'')
                throw new NotSupportedException("Oracle alternative quoting requires a dialect parser.");

            if (ch == '(')
            {
                depth++;
                i++;
                continue;
            }
            if (ch == ')')
            {
                depth--;
                if (depth < 0)
                    throw new NotSupportedException("Unbalanced SQL parentheses.");
                i++;
                continue;
            }

            if (ch == ';' && depth == 0)
            {
                if (!string.IsNullOrWhiteSpace(sql.Substring(i + 1)))
                    throw new NotSupportedException("Multiple SQL statements are not supported.");
                semicolon = i;
                break;
            }

            if (depth == 0 && (char.IsLetter(ch) || ch == '_'))
            {
                int start = i;
                i++;
                while (i < sql.Length && IdentifierPart(sql[i]))
                    i++;

                if (start > 0 && (sql[start - 1] == '@'
                    || sql[start - 1] == ':' || sql[start - 1] == '$'
                    || sql[start - 1] == '?'))
                    continue; // Named parameter: @where/:limit are not keywords.

                words.Add(new SqlWord(
                    sql.Substring(start, i - start).ToUpperInvariant(), start));
                continue;
            }
            i++;
        }

        if (depth != 0)
            throw new NotSupportedException("Unbalanced SQL parentheses.");

        return words;
    }

    private static bool IdentifierPart(char ch)
    {
        return char.IsLetterOrDigit(ch) || ch == '_' || ch == '$';
    }

    private static int SkipDelimited(
        string sql, int opening, char closing, bool backslashEscape)
    {
        int i = opening + 1;
        while (i < sql.Length)
        {
            if (backslashEscape && sql[i] == '\\' && i + 1 < sql.Length)
            {
                i += 2;
                continue;
            }
            if (sql[i] == closing)
            {
                if (i + 1 < sql.Length && sql[i + 1] == closing)
                {
                    i += 2;
                    continue;
                }
                return i + 1;
            }
            i++;
        }
        throw new NotSupportedException("Unterminated SQL string or quoted identifier.");
    }
}
