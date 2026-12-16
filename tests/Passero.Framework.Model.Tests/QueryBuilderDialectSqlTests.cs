using System;
using System.Collections.Generic;
using Dapper;
using Microsoft.Data.Sqlite;
using Passero.Framework;
using Passero.Framework.Controls;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// SQL composition tests without live database connections.
/// Verifies generated syntax and clause placement, not remote SQL execution.
/// </summary>
public sealed class QueryBuilderDialectSqlTests
{
    [Theory]
    [InlineData("Microsoft.Data.SqlClient.SqlConnection", DbDialect.SqlServer,
        "SELECT TOP (25) au_id FROM Authors WHERE tenant = @Tenant OR active = 1 ORDER BY au_id",
        "@p0", "WHERE (tenant = @Tenant OR active = 1) AND (", " ORDER BY au_id")]
    [InlineData("System.Data.SqlServerCe.SqlCeConnection", DbDialect.SqlServerCe,
        "SELECT TOP (25) au_id FROM Authors ORDER BY au_id",
        "@p0", "WHERE (", " ORDER BY au_id")]
    [InlineData("Npgsql.NpgsqlConnection", DbDialect.PostgreSql,
        "SELECT au_id FROM Authors WHERE note = 'ORDER BY literal' ORDER BY au_id LIMIT 25",
        "@p0", "WHERE (note = 'ORDER BY literal') AND (", " ORDER BY au_id LIMIT 25")]
    [InlineData("MySqlConnector.MySqlConnection", DbDialect.MySql,
        "SELECT au_id FROM Authors ORDER BY au_id LIMIT 25",
        "@p0", "WHERE (", " ORDER BY au_id LIMIT 25")]
    [InlineData("MariaDb.MariaDbConnection", DbDialect.MariaDb,
        "SELECT au_id FROM Authors LIMIT 25",
        "@p0", "WHERE (", " LIMIT 25")]
    [InlineData("Microsoft.Data.Sqlite.SqliteConnection", DbDialect.SQLite,
        "SELECT au_id FROM Authors LIMIT 25 OFFSET 5",
        "@p0", "WHERE (", " LIMIT 25 OFFSET 5")]
    [InlineData("Oracle.ManagedDataAccess.Client.OracleConnection", DbDialect.Oracle,
        "SELECT au_id FROM Authors WHERE tenant = :Tenant ORDER BY au_id OFFSET 0 ROWS FETCH NEXT 25 ROWS ONLY",
        ":p0", "WHERE (tenant = :Tenant) AND (", " ORDER BY au_id OFFSET 0 ROWS FETCH NEXT 25 ROWS ONLY")]
    [InlineData("FirebirdSql.Data.FirebirdClient.FbConnection", DbDialect.Firebird,
        "SELECT au_id FROM Authors ROWS 1 TO 25",
        "@p0", "WHERE (", " ROWS 1 TO 25")]
    [InlineData("IBM.Data.DB2.Core.DB2Connection", DbDialect.DB2,
        "SELECT au_id FROM Authors FETCH FIRST 25 ROWS ONLY",
        "@p0", "WHERE (", " FETCH FIRST 25 ROWS ONLY")]
    [InlineData("IBM.Data.DB2.iSeries.iDB2Connection", DbDialect.DB2i,
        "SELECT au_id FROM Authors FETCH FIRST 25 ROWS ONLY",
        "@p0", "WHERE (", " FETCH FIRST 25 ROWS ONLY")]
    public void FilterBeforeSortAndPagingUsesSelectedDialect(
        string providerType, DbDialect dialect, string baseSql,
        string expectedParameter, string expectedWhere, string expectedTail)
    {
        var features = ProviderFeaturesResolver.FromProviderTypeName(providerType);
        Assert.Equal(dialect, features.Dialect);
        using var builder = WithOneTextRule(features, baseSql);

        var result = builder.GetParameterizedSqlWhere();

        Assert.Contains("au_lname LIKE " + expectedParameter, result.WhereClause);
        Assert.Contains(expectedWhere, builder.SQLQuery);
        Assert.EndsWith(expectedTail, builder.SQLQuery);
        Assert.Contains(result.Parameters, entry =>
            entry.Key == expectedParameter && entry.Value is string value
            && value == "%O'Brien%");
        Assert.DoesNotContain("O'Brien", builder.SQLQuery);
    }

    [Fact]
    public void ExistingOrPrecedenceIsPreservedWhenAddingAnd()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Microsoft.Data.SqlClient.SqlConnection"),
            "SELECT * FROM Authors WHERE id = 1 OR id = 2 ORDER BY id");
        builder.GetParameterizedSqlWhere();

        Assert.Contains("WHERE (id = 1 OR id = 2) AND ((au_lname LIKE @p0))",
            builder.SQLQuery);
    }

    [Fact]
    public void NestedWhereAndLiteralKeywordsAreNotTreatedAsOuterClauses()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Npgsql.NpgsqlConnection"),
            "WITH a AS (SELECT au_id FROM Authors WHERE tenant = @Tenant) "
            + "SELECT au_id FROM a WHERE note = 'UNION ORDER BY' ORDER BY au_id");
        builder.GetParameterizedSqlWhere();

        Assert.Contains("WHERE (note = 'UNION ORDER BY') AND ((au_lname LIKE @p0))",
            builder.SQLQuery);
        Assert.Contains("WHERE tenant = @Tenant", builder.SQLQuery);
    }

    [Theory]
    [InlineData("SELECT * FROM Authors; DROP TABLE Authors")]
    [InlineData("SELECT * FROM Authors -- unsupported comment")]
    public void UnsupportedSqlFailsExplicitlyRatherThanChangingItsMeaning(string sql)
    {
        using var builder = WithOneTextRule(new ProviderFeatures(), sql);
        Assert.Throws<NotSupportedException>(() => builder.GetParameterizedSqlWhere());
    }

    [Theory]
    [InlineData("Microsoft.Data.SqlClient.SqlConnection",
        "SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors ORDER BY au_lname",
        "SELECT * FROM (SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors) _qbe_result WHERE (",
        " ORDER BY au_lname")]
    [InlineData("Npgsql.NpgsqlConnection",
        "SELECT au_lname, COUNT(*) AS matches FROM Authors GROUP BY au_lname HAVING COUNT(*) > 0 ORDER BY au_lname",
        "SELECT * FROM (SELECT au_lname, COUNT(*) AS matches FROM Authors GROUP BY au_lname HAVING COUNT(*) > 0) _qbe_result WHERE (",
        " ORDER BY au_lname")]
    [InlineData("Oracle.ManagedDataAccess.Client.OracleConnection",
        "SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors ORDER BY au_lname",
        "SELECT * FROM (SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors) _qbe_result WHERE (",
        " ORDER BY au_lname")]
    [InlineData("FirebirdSql.Data.FirebirdClient.FbConnection",
        "SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors ORDER BY au_lname",
        "SELECT * FROM (SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors) _qbe_result WHERE (",
        " ORDER BY au_lname")]
    [InlineData("IBM.Data.DB2.Core.DB2Connection",
        "SELECT au_lname, COUNT(*) AS matches FROM Authors GROUP BY au_lname HAVING COUNT(*) > 0 ORDER BY au_lname",
        "SELECT * FROM (SELECT au_lname, COUNT(*) AS matches FROM Authors GROUP BY au_lname HAVING COUNT(*) > 0) _qbe_result WHERE (",
        " ORDER BY au_lname")]
    public void AppDefinedComplexBaseQueriesAreFilteredAtTheirResult(
        string providerType, string baseSql, string expectedPrefix, string expectedSuffix)
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName(providerType), baseSql);
        var result = builder.GetParameterizedSqlWhere();
        Assert.StartsWith(expectedPrefix, builder.SQLQuery);
        Assert.EndsWith(expectedSuffix, builder.SQLQuery);
        Assert.Contains("au_lname LIKE ", result.WhereClause);
        Assert.Contains("O'Brien", Assert.Single(result.Parameters).Value as string);
        Assert.DoesNotContain("O'Brien", builder.SQLQuery);
    }

    [Fact]
    public void ComplexBaseQueryRetainsItsOwnRowLimitBeforeUiFiltering()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Microsoft.Data.Sqlite.SqliteConnection"),
            "SELECT au_lname FROM Authors UNION SELECT au_lname FROM BackupAuthors " +
            "ORDER BY au_lname LIMIT 3");
        builder.GetParameterizedSqlWhere();

        Assert.StartsWith("SELECT * FROM (SELECT au_lname FROM Authors UNION", builder.SQLQuery);
        Assert.Contains("ORDER BY au_lname LIMIT 3) _qbe_result WHERE (", builder.SQLQuery);
    }

    [Fact]
    public void CteWithGroupingRemainsScopedToItsOriginalBaseQuery()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Npgsql.NpgsqlConnection"),
            "WITH a AS (SELECT au_lname FROM Authors WHERE tenant = @Tenant) " +
            "SELECT au_lname, COUNT(*) AS n FROM a GROUP BY au_lname HAVING COUNT(*) > 0 ORDER BY au_lname");
        builder.GetParameterizedSqlWhere();

        Assert.StartsWith("WITH a AS (SELECT au_lname FROM Authors WHERE tenant = @Tenant) SELECT * FROM (", builder.SQLQuery);
        Assert.Contains("GROUP BY au_lname HAVING COUNT(*) > 0) _qbe_result WHERE (", builder.SQLQuery);
        Assert.EndsWith(" ORDER BY au_lname", builder.SQLQuery);
    }

    [Theory]
    [InlineData("System.Data.Odbc.OdbcConnection")]
    [InlineData("System.Data.OleDb.OleDbConnection")]
    public void PositionalOnlyProvidersRequireExplicitOrderedBinding(string providerName)
    {
        var features = ProviderFeaturesResolver.FromProviderTypeName(providerName);
        Assert.True(features.SupportsPositionalParameters);
        Assert.False(features.SupportsNamedParameters);
        using var builder = WithOneTextRule(features, "SELECT * FROM Authors");
        Assert.Throws<NotSupportedException>(() => builder.GetParameterizedSqlWhere());
    }

    [Theory]
    [InlineData("SELECT * FROM Authors UNION SELECT * FROM BackupAuthors")]
    [InlineData("SELECT * FROM Authors GROUP BY region")]
    public void ExistingSqlIsUnchangedWhenNoUiPredicateIsDefined(string sql)
    {
        using var builder = new QueryBuilderControl { DefaultSQLQuery = sql };
        builder.ClearRules();
        builder.GetParameterizedSqlWhere();
        Assert.Equal(sql, builder.SQLQuery);
    }

    [Fact]
    public void StandaloneDefaultRetainsLegacyAtParameterSyntax()
    {
        using var builder = WithOneTextRule(new ProviderFeatures(), "SELECT * FROM Authors");
        var result = builder.GetParameterizedSqlWhere();
        Assert.Contains("LIKE @p0", result.WhereClause);
        Assert.Contains(result.Parameters, entry => entry.Key == "@p0");
    }

    [Fact]
    public void MandatoryBaseSqlParametersRemainAvailableWithOraclePlaceholder()
    {
        var required = new DynamicParameters();
        required.Add("Tenant", "abr", System.Data.DbType.String, size: 16);
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Oracle.ManagedDataAccess.Client.OracleConnection"),
            "SELECT * FROM Authors WHERE tenant = :Tenant");
        builder.DefaultSQLQueryParameters = required;

        var result = builder.GetParameterizedSqlWhere();

        Assert.Equal("abr", builder.Parameters.Get<string>("Tenant"));
        Assert.Equal("abr", required.Get<string>("Tenant"));
        Assert.Contains("au_lname LIKE :p0", result.WhereClause);
    }

    [Fact]
    public void PostgreSqlDollarQuotedLiteralsDoNotConfuseClausePlacement()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Npgsql.NpgsqlConnection"),
            "SELECT au_id FROM Authors WHERE note = $$UNION ORDER BY$$ LIMIT 25");
        builder.GetParameterizedSqlWhere();
        Assert.Contains("WHERE (note = $$UNION ORDER BY$$) AND ((au_lname LIKE @p0))",
            builder.SQLQuery);
        Assert.EndsWith(" LIMIT 25", builder.SQLQuery);
    }

    [Fact]
    public void OracleSavedRulesResolveColonPrefixedParameters()
    {
        using var builder = new QueryBuilderControl
        {
            ProviderFeatures = ProviderFeaturesResolver.FromProviderTypeName(
                "Oracle.ManagedDataAccess.Client.OracleConnection")
        };
        builder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "au_lname",
                SqlFieldName = "au_lname",
                Type = QueryGridFieldType.String
            }
        });

        var parameters = new DynamicParameters();
        parameters.Add("p0", "%Smith%");
        builder.LoadQueryFromSql(
            "SELECT * FROM Authors WHERE au_lname LIKE :p0", parameters);

        var rule = Assert.Single(builder.GetRules().Rules);
        Assert.Equal("contains", rule.Operator);
        Assert.Equal("Smith", rule.Value);
    }

    [Fact]
    public void QuotedIdentifiersAndSemicolonDoNotMoveTheFilter()
    {
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromProviderTypeName("Microsoft.Data.SqlClient.SqlConnection"),
            "SELECT [order by] FROM [where] WHERE [where] = @Tenant ORDER BY [order by];");
        builder.GetParameterizedSqlWhere();
        Assert.Contains("WHERE ([where] = @Tenant) AND ((au_lname LIKE @p0))",
            builder.SQLQuery);
        Assert.EndsWith(" ORDER BY [order by];", builder.SQLQuery);
    }

    [Fact]
    public void SqliteExecutesUiPredicateOnUnionResultWithoutMovingBaseLimit()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        connection.Execute(
            "CREATE TABLE authors (au_lname TEXT); " +
            "INSERT INTO authors (au_lname) VALUES ('Alpha'),('Beta'),('Charlie'),('Delta');");

        var mandatory = new DynamicParameters();
        mandatory.Add("Excluded", "NotPresent", System.Data.DbType.String, size: 32);
        using var builder = WithOneTextRule(
            ProviderFeaturesResolver.FromConnection(connection),
            "SELECT au_lname FROM authors WHERE au_lname <> @Excluded " +
            "UNION SELECT au_lname FROM authors WHERE au_lname <> 'NotPresent' " +
            "ORDER BY au_lname LIMIT 2");
        builder.DefaultSQLQueryParameters = mandatory;

        // Delta exists in the underlying table, but NOT in the first two
        // rows returned by the application-defined UNION/LIMIT base query.
        builder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname", Operator = "equal", Value = "Delta"
                }
            }
        });
        builder.GetParameterizedSqlWhere();
        Assert.Contains("ORDER BY au_lname LIMIT 2) _qbe_result WHERE", builder.SQLQuery);
        Assert.Empty(connection.Query<string>(builder.SQLQuery, builder.Parameters));

        builder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname", Operator = "equal", Value = "Alpha"
                }
            }
        });
        builder.GetParameterizedSqlWhere();
        Assert.Equal(new[] { "Alpha" },
            connection.Query<string>(builder.SQLQuery, builder.Parameters).ToArray());
        Assert.Equal("NotPresent", mandatory.Get<string>("Excluded"));
    }

    [Fact]
    public void SqliteExecutesUiPredicateOnGroupedHavingResult()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        connection.Execute(
            "CREATE TABLE authors (au_lname TEXT); " +
            "INSERT INTO authors (au_lname) VALUES ('Green'),('Green'),('Blue');");

        var mandatory = new DynamicParameters();
        mandatory.Add("minimum", 1);
        using var builder = new QueryBuilderControl
        {
            ProviderFeatures = ProviderFeaturesResolver.FromConnection(connection),
            DefaultSQLQuery = "SELECT au_lname AS label, COUNT(*) AS matches " +
                "FROM authors GROUP BY au_lname HAVING COUNT(*) >= @minimum ORDER BY label",
            DefaultSQLQueryParameters = mandatory
        };
        builder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "label", SqlFieldName = "label", Type = QueryGridFieldType.String
            }
        });
        builder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode { Field = "label", Operator = "equal", Value = "Green" }
            }
        });

        builder.GetParameterizedSqlWhere();
        Assert.Contains("GROUP BY au_lname HAVING COUNT(*) >= @minimum)", builder.SQLQuery);
        Assert.Contains("_qbe_result WHERE ((label = @p0))", builder.SQLQuery);
        var results = connection.Query(builder.SQLQuery, builder.Parameters).ToArray();
        Assert.Single(results);
        Assert.Equal("Green", (string)results[0].label);
        Assert.Equal(2L, (long)results[0].matches);
    }

    private static QueryBuilderControl WithOneTextRule(ProviderFeatures features, string sql)
    {
        var builder = new QueryBuilderControl
        {
            ProviderFeatures = features,
            DefaultSQLQuery = sql
        };

        builder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "au_lname",
                SqlFieldName = "au_lname",
                Type = QueryGridFieldType.String
            }
        });

        builder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname",
                    Operator = "contains",
                    Value = "O'Brien"
                }
            }
        });
        return builder;
    }
}
