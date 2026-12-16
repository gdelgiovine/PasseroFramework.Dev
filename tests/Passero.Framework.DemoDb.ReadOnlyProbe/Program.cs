using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Passero.Framework.Base;
using Passero.Framework.Controls;
using PasseroDemo.Models;
using System.Reflection;

// Prefer Windows Integrated Security on a self-hosted, domain-authorized Windows runner.
// Secret-based connection strings remain an optional fallback. Never print a connection string.
var server = Environment.GetEnvironmentVariable("PASSERO_DEMO_SQL_SERVER");
var supplied = Environment.GetEnvironmentVariable("PASSERO_DEMO_DB_CONNECTION_STRING");
var trustCertificate = string.Equals(
    Environment.GetEnvironmentVariable("PASSERO_DEMO_TRUST_SERVER_CERTIFICATE"),
    "true", StringComparison.OrdinalIgnoreCase);

if (string.IsNullOrWhiteSpace(server) && string.IsNullOrWhiteSpace(supplied))
{
    Console.Error.WriteLine("SKIPPED: neither PASSERO_DEMO_SQL_SERVER nor a private connection string is configured.");
    return 2;
}

int checks = 0;
string phase = "setup";
try
{
    var builder = !string.IsNullOrWhiteSpace(server)
        ? new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = "pubs",
            IntegratedSecurity = true,
            Encrypt = true,
            TrustServerCertificate = trustCertificate
        }
        : new SqlConnectionStringBuilder(supplied);

    builder.ApplicationName = "Passero.Model.ReadOnlyProbe";
    builder.ConnectTimeout = 12;

    if (!string.IsNullOrWhiteSpace(server))
        Console.WriteLine("Using Windows Integrated Security with the runner service identity.");
    // The SQL connection is used exclusively for SELECT; a read-only login is recommended.
    phase = "sql-open";
    using var connection = new SqlConnection(builder.ConnectionString);
    await connection.OpenAsync();
    if (!string.Equals(connection.Database, "pubs", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("The supplied connection does not target the expected demo database 'pubs'.");

    // Check expected Pubs schema before materializing models.
    phase = "schema-query";
    using (var command = connection.CreateCommand())
    {
        command.CommandText = @"SELECT COUNT(*)
FROM sys.tables
WHERE name IN ('authors','publishers','titles')";
        var count = Convert.ToInt32(await command.ExecuteScalarAsync());
        if (count != 3)
            throw new InvalidOperationException("Demo database does not contain the expected authors/publishers/titles tables.");
    }
    checks++;
    Console.WriteLine("PASS demo Pubs schema");

    // Confirm the presence of real source rows independently of the ORM mapping.
    phase = "authors-raw-query";
    using (var raw = connection.CreateCommand())
    {
        raw.CommandText = "SELECT TOP (3) au_id FROM dbo.authors ORDER BY au_id";
        using var reader = await raw.ExecuteReaderAsync();
        int rows = 0, blank = 0;
        while (await reader.ReadAsync())
        {
            rows++;
            if (reader.IsDBNull(0) || string.IsNullOrWhiteSpace(reader.GetString(0))) blank++;
        }
        Console.WriteLine($"DIAGNOSTIC ADO.NET authors: rows={rows}; blank_ids={blank}");
    }

    using (var db = new DapperDbContext(connection, ownsConnection: false))
    {
        phase = "authors-dapper-query";
        var authors = db.SqlQuery<Author>("SELECT TOP (3) * FROM dbo.authors ORDER BY au_id").ToList();
        phase = "authors-dapper-check";
        var blankAuthors = authors.Count(a => string.IsNullOrWhiteSpace(a.au_id));
        Console.WriteLine($"DIAGNOSTIC Dapper Author: rows={authors.Count}; blank_ids={blankAuthors}");
        if (blankAuthors != 0)
            throw new InvalidOperationException("Dapper Author materialization returned blank identifiers.");
        checks++;
        Console.WriteLine($"PASS Dapper Author SELECT (rows: {authors.Count})");

        // Regression: DapperDbContext must unwrap both one and multiple parameter
        // objects before sending them to Dapper. Uses read-only parameterized queries.
        if (authors.Count == 0)
            throw new InvalidOperationException("Expected at least one author for parameterized query checks.");
        phase = "authors-dapper-one-parameter-bag";
        var single = db.SqlQuery<Author>(
            "SELECT TOP (1) * FROM dbo.authors WHERE au_id = @authorId",
            new { authorId = authors[0].au_id }).ToList();
        if (single.Count != 1 || single[0].au_id != authors[0].au_id)
            throw new InvalidOperationException("Parameterized Dapper Author read did not return the expected row.");
        checks++;
        Console.WriteLine("PASS Dapper Author SELECT (one parameter bag)");

        phase = "authors-dapper-two-parameter-bags";
        var combined = db.SqlQuery<Author>(
            "SELECT TOP (1) * FROM dbo.authors WHERE au_id = @authorId AND au_lname = @authorLastName",
            new { authorId = authors[0].au_id },
            new { authorLastName = authors[0].au_lname }).ToList();
        if (combined.Count != 1 || combined[0].au_id != authors[0].au_id)
            throw new InvalidOperationException("Combined-parameter Dapper Author read did not return the expected row.");
        checks++;
        Console.WriteLine("PASS Dapper Author SELECT (two parameter bags)");

        phase = "publishers-dapper-query";
        var publishers = db.SqlQuery<Publisher>("SELECT TOP (3) * FROM dbo.publishers ORDER BY pub_id").ToList();
        phase = "publishers-dapper-check";
        if (publishers.Any(p => string.IsNullOrWhiteSpace(p.pub_id)))
            throw new InvalidOperationException("Dapper Publisher materialization returned blank identifiers.");
        checks++;
        Console.WriteLine($"PASS Dapper Publisher SELECT (rows: {publishers.Count})");

        // Chiave primaria composta reale di pubs: (au_id, title_id).
        phase = "titleauthor-dapper-query";
        var titleAuthors = db.SqlQuery<Titleauthor>(
            "SELECT TOP (3) * FROM dbo.titleauthor ORDER BY au_id, title_id").ToList();
        if (titleAuthors.Any(x => string.IsNullOrWhiteSpace(x.au_id) || string.IsNullOrWhiteSpace(x.title_id)))
            throw new InvalidOperationException("Dapper Titleauthor returned incomplete composite keys.");
        checks++;
        Console.WriteLine($"PASS Dapper Titleauthor composite-key SELECT (rows: {titleAuthors.Count})");
    }

    // A separate ORM context checks EF Core mapping on the identical demo model.
    // The context owns its connection; only reads are performed.
    using (var ef = ORMContextFactory.Create(ORMType.EntityFrameworkCore, builder.ConnectionString, new[] { typeof(Author), typeof(Titleauthor) }))
    {
        phase = "authors-efcore-query";
        var authors = await ef.ToListAsync(ef.Set<Author>().Take(3));
        phase = "authors-efcore-check";
        if (authors.Any(a => string.IsNullOrWhiteSpace(a.au_id)))
            throw new InvalidOperationException("EF Core Author materialization returned blank identifiers.");
        checks++;
        Console.WriteLine($"PASS EF Core Author SELECT (rows: {authors.Count})");

        phase = "titleauthor-efcore-query";
        var titleAuthors = await ef.ToListAsync(ef.Set<Titleauthor>().Take(3));
        if (titleAuthors.Any(x => string.IsNullOrWhiteSpace(x.au_id) || string.IsNullOrWhiteSpace(x.title_id)))
            throw new InvalidOperationException("EF Core Titleauthor returned incomplete composite keys.");
        checks++;
        Console.WriteLine($"PASS EF Core Titleauthor composite-key SELECT (rows: {titleAuthors.Count})");
    }

    // Repository regressions: an empty query must clear the previously selected
    // model and its shadow, in both synchronous and asynchronous flows.
    using (var repository = new Passero.Framework.Repository<Author>())
    {
        repository.DbConnection = connection;
        phase = "repository-first-row";
        var initial = repository.GetItems("SELECT TOP (1) * FROM dbo.authors ORDER BY au_id");
        if (initial.Value == null || initial.Value.Count != 1 || repository.ModelItem == null)
            throw new InvalidOperationException("Repository did not load initial row.");

        phase = "repository-empty-sync";
        var empty = repository.GetItems("SELECT TOP (1) * FROM dbo.authors WHERE 1=0");
        if (empty.Value == null || empty.Value.Count != 0 || repository.ModelItem != null
            || repository.ModelItemShadow != null || repository.CurrentModelItemIndex != -1)
            throw new InvalidOperationException("Synchronous empty query left stale selected model.");
        checks++;
        Console.WriteLine("PASS Repository synchronous empty query clears current model and shadow");

        phase = "repository-reload-row";
        var again = await repository.GetItemsAsync("SELECT TOP (1) * FROM dbo.authors ORDER BY au_id");
        if (again.Value == null || again.Value.Count != 1 || repository.ModelItem == null)
            throw new InvalidOperationException("Repository async reload did not find a row.");

        phase = "repository-empty-async";
        var emptyAsync = await repository.GetItemsAsync("SELECT TOP (1) * FROM dbo.authors WHERE 1=0");
        if (emptyAsync.Value == null || emptyAsync.Value.Count != 0 || repository.ModelItem != null
            || repository.ModelItemShadow != null || repository.CurrentModelItemIndex != -1)
            throw new InvalidOperationException("Asynchronous empty query left stale selected model.");
        checks++;
        Console.WriteLine("PASS Repository asynchronous empty query clears current model and shadow");
    }

    // Exercise the actual QBEForm.BuildQuery3() SQL against the real Pubs
    // database, then compare the ordered TOP result to a direct read-only
    // SQL Server query. No changes to the database are performed.
    phase = "qbe-buildquery3-readonly";
    using (var qbe = new QBEForm<Author>())
    {
        qbe.BaseSQLQuery = "SELECT au_id, au_lname FROM dbo.authors";
        qbe.TopRows = 3;
        qbe.OrderBy = "au_id";
        qbe.ProviderFeatures = Passero.Framework.ProviderFeaturesResolver.FromConnection(connection);

        var build = typeof(QBEForm<Author>).GetMethod(
            "BuildQuery3", BindingFlags.Instance | BindingFlags.NonPublic);
        if (build == null)
            throw new InvalidOperationException("QBEForm.BuildQuery3 was not found.");

        build.Invoke(qbe, new object[] { true });

        if (!qbe.SQLQuery.Contains(" ORDER BY au_id", StringComparison.OrdinalIgnoreCase)
            || !qbe.SQLQuery.Contains("TOP (3)", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("QBE SQL Server sort and limit order is incorrect.");

        phase = "qbe-live-order-limit";
        var actualIds = new List<string>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = qbe.SQLQuery;
            using var reader = await query.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                actualIds.Add(reader.GetString(0));
        }

        var expectedIds = new List<string>();
        using (var query = connection.CreateCommand())
        {
            query.CommandText = "SELECT TOP (3) au_id FROM dbo.authors ORDER BY au_id";
            using var reader = await query.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                expectedIds.Add(reader.GetString(0));
        }

        if (actualIds.Count != expectedIds.Count || !actualIds.SequenceEqual(expectedIds))
            throw new InvalidOperationException("QBE generated SQL differs from the ordered TOP reference result.");

        checks++;
        Console.WriteLine("PASS SQL Server LIVE QBEForm.BuildQuery3 ORDER BY + TOP (read-only)");
    }

    // The QueryBuilder's extra filter applies to the final result of an
    // application-defined UNION or GROUP BY/HAVING. These constructs are
    // deliberately not generated or interpreted by the QueryBuilder.
    phase = "querybuilder-complex-base-readonly";
    string knownAuthorId;
    string knownLastName;
    using (var cmd = connection.CreateCommand())
    {
        cmd.CommandText = "SELECT TOP (1) au_id, au_lname FROM dbo.authors ORDER BY au_id";
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            throw new InvalidOperationException("Pubs has no author for QueryBuilder LIVE verification.");
        knownAuthorId = reader.GetString(0);
        knownLastName = reader.GetString(1);
    }

    using (var queryBuilder = new QueryBuilderControl
    {
        ProviderFeatures = Passero.Framework.ProviderFeaturesResolver.FromConnection(connection),
        DefaultSQLQuery =
            "SELECT au_id, au_lname FROM dbo.authors WHERE au_id = @BaseId " +
            "UNION ALL SELECT au_id, au_lname FROM dbo.authors WHERE 1=0 ORDER BY au_id"
    })
    {
        var mandatory = new Dapper.DynamicParameters();
        mandatory.Add("BaseId", knownAuthorId, DbType.String, size: 11);
        queryBuilder.DefaultSQLQueryParameters = mandatory;
        queryBuilder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "au_lname", SqlFieldName = "au_lname",
                Type = QueryGridFieldType.String
            }
        });
        queryBuilder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname", Operator = "equal", Value = knownLastName
                }
            }
        });

        queryBuilder.GetParameterizedSqlWhere();
        if (!queryBuilder.SQLQuery.Contains(") _qbe_result WHERE (",
                StringComparison.Ordinal)
            || !queryBuilder.SQLQuery.EndsWith(" ORDER BY au_id",
                StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("UNION base result was not filtered externally.");

        var actual = connection.Query<string>(queryBuilder.SQLQuery, queryBuilder.Parameters).ToList();
        if (actual.Count != 1 || actual[0] != knownAuthorId)
            throw new InvalidOperationException("SQL Server LIVE UNION base filter is incorrect.");

        // An additional UI filter that matches nothing cannot expand
        // the mandatory BaseId restriction in the original application SQL.
        queryBuilder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname", Operator = "equal",
                    Value = knownLastName + "_unmatched"
                }
            }
        });
        queryBuilder.GetParameterizedSqlWhere();
        if (connection.Query<string>(queryBuilder.SQLQuery, queryBuilder.Parameters).Any())
            throw new InvalidOperationException("UI filtering widened the protected UNION base query.");

        checks++;
        Console.WriteLine("PASS SQL Server LIVE QueryBuilder filters UNION result without changing base parameters (read-only)");
    }

    phase = "querybuilder-having-readonly";
    using (var queryBuilder = new QueryBuilderControl
    {
        ProviderFeatures = Passero.Framework.ProviderFeaturesResolver.FromConnection(connection),
        DefaultSQLQuery = "SELECT au_lname, COUNT(*) AS author_count FROM dbo.authors " +
            "GROUP BY au_lname HAVING COUNT(*) >= @MinAuthors ORDER BY au_lname"
    })
    {
        var mandatory = new Dapper.DynamicParameters();
        mandatory.Add("MinAuthors", 1);
        queryBuilder.DefaultSQLQueryParameters = mandatory;
        queryBuilder.SetColumns(new[]
        {
            new QueryBuilderColumn
            {
                Field = "au_lname", SqlFieldName = "au_lname",
                Type = QueryGridFieldType.String
            }
        });
        queryBuilder.LoadRules(new QueryBuilderRuleSet
        {
            Condition = "and",
            Rules = new List<QueryBuilderRuleNode>
            {
                new QueryBuilderRuleNode
                {
                    Field = "au_lname", Operator = "equal", Value = knownLastName
                }
            }
        });

        queryBuilder.GetParameterizedSqlWhere();
        var surnames = connection.Query<string>(
            queryBuilder.SQLQuery, queryBuilder.Parameters).ToList();
        if (surnames.Count != 1 || surnames[0] != knownLastName)
            throw new InvalidOperationException("SQL Server LIVE grouped HAVING filter is incorrect.");
        checks++;
        Console.WriteLine("PASS SQL Server LIVE QueryBuilder filters grouped HAVING result (read-only)");
    }

    Console.WriteLine($"DEMO DB READ-ONLY PROBE: Passed={checks}; Failed=0");
    return 0;
}
catch (SqlException ex)
{
    // Numerical diagnostics only: server/instance names, connection strings and credentials
    // must never be echoed in GitHub Actions logs.
    var sqlCode = ex.Number;
    var sqlState = ex.State;
    var innerType = ex.InnerException?.GetType().Name ?? "None";
    Console.Error.WriteLine(
        $"DEMO DB READ-ONLY PROBE FAILED at check {checks + 1} ({phase}): SqlException; Number={sqlCode}; State={sqlState}; HResult=0x{ex.HResult:X8}; InnerType={innerType}");
    return 1;
}
catch (Exception ex)
{
    // Safe failure fingerprint: type, inner type, and throwing method only.
    // No exception message/SQL text, connection string or database values are logged.
    var origin = new System.Diagnostics.StackTrace(ex, false).GetFrame(0)?.GetMethod();
    var className = origin?.DeclaringType?.FullName ?? "Unknown";
    var method = origin?.Name ?? "Unknown";
    var inner = ex.InnerException?.GetType().Name ?? "None";
    Console.Error.WriteLine(
        $"DEMO DB READ-ONLY PROBE FAILED at check {checks + 1} ({phase}): {ex.GetType().Name}; Origin={className}.{method}; Inner={inner}");
    return 1;
}
