using System;
using Passero.Framework;

namespace Passero.Framework.Controls
{
    /// <summary>
    /// SQL composition shared by the initial QBE QueryGrid branches.
    /// Apply ORDER BY before the vendor-specific row limit on a single SELECT.
    /// For UNION, keep the legacy per-branch row limits and sort the final set.
    /// </summary>
    internal static class QbeInitialSqlComposer
    {
        internal static string Compose(
            string baseSelectSql,
            string selectRowSql,
            string orderByClause,
            ProviderFeatures features,
            int topRows)
        {
            if (string.IsNullOrWhiteSpace(baseSelectSql))
                throw new ArgumentException("A base SELECT is required.", nameof(baseSelectSql));
            if (features == null)
                throw new ArgumentNullException(nameof(features));

            if (string.IsNullOrWhiteSpace(selectRowSql))
            {
                // Oracle OFFSET/FETCH, DB2 FETCH FIRST, Firebird ROWS and
                // LIMIT-based providers require ORDER BY before the row limit.
                // SQL Server TOP is also valid in this ordering.
                var orderedSelect = AppendOrderBy(baseSelectSql, orderByClause);
                return SqlDialectBuilder.ApplyLimit(orderedSelect, features, topRows);
            }

            // QBESelectRow creates a UNION of two independently limited branches.
            // Preserve this behavior. LIMIT/FETCH/ROWS are not legal directly on
            // both arms of a compound SELECT: use derived tables for these.
            var baseLimited = SqlDialectBuilder.ApplyLimit(baseSelectSql, features, topRows);
            var selectLimited = SqlDialectBuilder.ApplyLimit(selectRowSql, features, topRows);

            string union;
            if (features.LimitStyle == LimitStyle.Top)
            {
                // Preserve the original SQL Server/SQL CE TOP + UNION shape.
                union = baseLimited + " UNION " + selectLimited;
            }
            else
            {
                // No AS keyword: Oracle does not accept AS for table aliases.
                union = "SELECT * FROM (" + baseLimited + ") _qbe_base"
                    + " UNION SELECT * FROM (" + selectLimited + ") _qbe_selected";
            }

            return AppendOrderBy(union, orderByClause);
        }

        private static string AppendOrderBy(string sql, string orderByClause)
        {
            if (string.IsNullOrWhiteSpace(orderByClause))
                return sql;
            return sql.TrimEnd() + " ORDER BY " + orderByClause.Trim();
        }
    }
}
