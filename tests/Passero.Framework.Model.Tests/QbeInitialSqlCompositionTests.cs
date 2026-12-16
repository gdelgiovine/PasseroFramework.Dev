using System;
using System.Collections.Generic;
using System.Data;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Passero.Framework;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using Xunit;

namespace Passero.Framework.Model.Tests;

/// <summary>
/// QBE initial query generation: real SQLite execution and structural SQL
/// contracts for the other supported dialects. No production database writes.
/// </summary>
public sealed class QbeInitialSqlCompositionTests
{
    [Theory]
    [InlineData("Microsoft.Data.SqlClient.SqlConnection",
        "SELECT TOP (2) * FROM authors ORDER BY au_id")]
    [InlineData("System.Data.SqlServerCe.SqlCeConnection",
        "SELECT TOP (2) * FROM authors ORDER BY au_id")]
    [InlineData("Npgsql.NpgsqlConnection",
        "SELECT * FROM authors ORDER BY au_id LIMIT 2")]
    [InlineData("MySqlConnector.MySqlConnection",
        "SELECT * FROM authors ORDER BY au_id LIMIT 2")]
    [InlineData("MariaDb.MariaDbConnection",
        "SELECT * FROM authors ORDER BY au_id LIMIT 2")]
    [InlineData("Microsoft.Data.Sqlite.SqliteConnection",
        "SELECT * FROM authors ORDER BY au_id LIMIT 2")]
    [InlineData("Oracle.ManagedDataAccess.Client.OracleConnection",
        "SELECT * FROM authors ORDER BY au_id OFFSET 0 ROWS FETCH NEXT 2 ROWS ONLY")]
    [InlineData("FirebirdSql.Data.FirebirdClient.FbConnection",
        "SELECT * FROM authors ORDER BY au_id ROWS 1 TO 2")]
    [InlineData("IBM.Data.DB2.Core.DB2Connection",
        "SELECT * FROM authors ORDER BY au_id FETCH FIRST 2 ROWS ONLY")]
    [InlineData("IBM.Data.DB2.iSeries.iDB2Connection",
        "SELECT * FROM authors ORDER BY au_id FETCH FIRST 2 ROWS ONLY")]
    public void AppliesRowLimitOnlyAfterSortingForEachSupportedDialect(
        string providerType, string expected)
    {
        var features = ProviderFeaturesResolver.FromProviderTypeName(providerType);
        Assert.Equal(expected, Compose(
            "SELECT * FROM authors", null, "au_id", features, 2));
    }

    [Theory]
    [InlineData("Microsoft.Data.SqlClient.SqlConnection")]
    [InlineData("Npgsql.NpgsqlConnection")]
    [InlineData("Microsoft.Data.Sqlite.SqliteConnection")]
    [InlineData("Oracle.ManagedDataAccess.Client.OracleConnection")]
    [InlineData("FirebirdSql.Data.FirebirdClient.FbConnection")]
    [InlineData("IBM.Data.DB2.Core.DB2Connection")]
    public void UnionKeepsBranchLocalLimitsAndFinalSort(string providerType)
    {
        var features = ProviderFeaturesResolver.FromProviderTypeName(providerType);
        string sql = Compose(
            "SELECT au_id FROM authors WHERE au_id >= 'B'",
            "SELECT au_id FROM authors WHERE au_id <= 'C'",
            "au_id", features, 2);

        Assert.Contains(" UNION ", sql);
        Assert.EndsWith(" ORDER BY au_id", sql);

        if (features.LimitStyle == LimitStyle.Top)
        {
            Assert.Equal(2, CountOccurrences(sql, "TOP (2)"));
        }
        else
        {
            Assert.Contains("SELECT * FROM (", sql);
            Assert.Contains(") _qbe_base UNION SELECT * FROM (", sql);
            Assert.Contains(") _qbe_selected", sql);
        }
    }

    [Fact]
    public void ActualBuildQuery3SqlExecutesAgainstInMemorySQLite()
    {
        using var connection = OpenDatabaseWithAuthors();
        using var form = new QBEForm<Author>
        {
            BaseSQLQuery = "SELECT au_id, au_lname FROM authors WHERE au_id >= 'B'",
            OrderBy = "au_id",
            TopRows = 2,
            ProviderFeatures = ProviderFeaturesResolver.FromConnection(connection)
        };

        // Calls the real QBEForm.BuildQuery3 pipeline, including its SQL
        // table/subquery and limit selection, not a copied SQL expression.
        var build = typeof(QBEForm<Author>).GetMethod(
            "BuildQuery3", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(build);
        build!.Invoke(form, new object[] { true });

        Assert.Contains(" ORDER BY au_id LIMIT 2", form.SQLQuery);
        Assert.Equal(new[] { "B", "C" }, ExecuteIdQuery(connection, form.SQLQuery));
        Assert.Equal(form.SQLQuery, form.SQLQuerySelector);
    }

    [Fact]
    public void ActualSQLiteExecutesUnionWithLimitsOnBothSelects()
    {
        using var connection = OpenDatabaseWithAuthors();
        var features = ProviderFeaturesResolver.FromConnection(connection);
        var sql = Compose(
            "SELECT au_id FROM authors WHERE au_id >= 'C' ORDER BY au_id",
            "SELECT au_id FROM authors WHERE au_id <= 'B' ORDER BY au_id",
            "au_id", features, 2);

        Assert.Contains(") _qbe_base UNION SELECT * FROM (", sql);
        Assert.Equal(new[] { "A", "B", "C", "D" }, ExecuteIdQuery(connection, sql));
    }

    [Fact]
    public void SQLiteOrderByBeforeLimitChangesWhichRowsAreSelected()
    {
        using var connection = OpenDatabaseWithAuthors();
        var features = ProviderFeaturesResolver.FromConnection(connection);
        var sql = Compose("SELECT au_id FROM authors", null, "au_id DESC", features, 2);

        Assert.Equal(new[] { "D", "C" }, ExecuteIdQuery(connection, sql));
    }

    private static SqliteConnection OpenDatabaseWithAuthors()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "CREATE TABLE authors (au_id TEXT PRIMARY KEY, au_lname TEXT); "
          + "INSERT INTO authors (au_id, au_lname) VALUES "
          + "('D','Delta'),('B','Beta'),('A','Alpha'),('C','Charlie');";
        command.ExecuteNonQuery();
        return connection;
    }

    private static IList<string> ExecuteIdQuery(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
            rows.Add(reader.GetString(0));
        return rows;
    }

    private static string Compose(
        string baseSql, string? selectSql, string? orderBy,
        ProviderFeatures features, int take)
    {
        var type = typeof(QBEForm<Author>).Assembly.GetType(
            "Passero.Framework.Controls.QbeInitialSqlComposer");
        Assert.NotNull(type);
        var method = type!.GetMethod(
            "Compose", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return Assert.IsType<string>(
            method!.Invoke(null, new object?[] { baseSql, selectSql, orderBy, features, take }));
    }

    private static int CountOccurrences(string source, string fragment)
    {
        int count = 0, from = 0;
        while ((from = source.IndexOf(fragment, from, StringComparison.Ordinal)) >= 0)
        {
            count++;
            from += fragment.Length;
        }
        return count;
    }
}
