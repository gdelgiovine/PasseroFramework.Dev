using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Passero.Framework;

internal static class Program
{
    private static int Main()
    {
        try
        {
            // Loads real assemblies with .NET Framework's Fusion binding machinery.
            // A successful compile alone cannot guarantee these assemblies are deployed.
            VerifyAssembly("Microsoft.Bcl.AsyncInterfaces");
            VerifyAssembly("Microsoft.Bcl.TimeProvider");
            VerifyAssembly("Microsoft.Bcl.Cryptography");
            VerifyAssembly("System.Text.Json");

            const string sample = "passero-security-regression";
            var json = System.Text.Json.JsonSerializer.Serialize(sample);
            if (System.Text.Json.JsonSerializer.Deserialize<string>(json) != sample)
                throw new InvalidOperationException("System.Text.Json round-trip failed.");
            Console.WriteLine("PASS net48 System.Text.Json round-trip");

            var sqlClient = typeof(SqlConnection).Assembly;
            VerifyAssemblyLocation(sqlClient);
            Console.WriteLine("PASS net48 Microsoft.Data.SqlClient assembly load (version " + sqlClient.GetName().Version + ")");

            // Force type resolution in the library, not only NuGet metadata inspection.
            var modelType = typeof(ModelBase);
            VerifyAssemblyLocation(modelType.Assembly);
            Console.WriteLine("PASS net48 Passero.Framework assembly load");

            // EF6 external contexts must not require network access for these
            // lifetime and delegation checks.
            Ef6ExternalContextSafetyChecks.VerifyOffline();

            string server = Environment.GetEnvironmentVariable("PASSERO_DEMO_SQL_SERVER");
            string connectionString = Environment.GetEnvironmentVariable("PASSERO_DEMO_DB_CONNECTION_STRING");
            if (string.IsNullOrWhiteSpace(server) && string.IsNullOrWhiteSpace(connectionString))
            {
                Console.WriteLine("SKIPPED net48 SQL live connection: server not configured");
            }
            else
            {
                var cs = string.IsNullOrWhiteSpace(server)
                    ? new SqlConnectionStringBuilder(connectionString)
                    : new SqlConnectionStringBuilder
                    {
                        DataSource = server,
                        InitialCatalog = "pubs",
                        IntegratedSecurity = true,
                        Encrypt = true,
                        TrustServerCertificate = string.Equals(
                            Environment.GetEnvironmentVariable("PASSERO_DEMO_TRUST_SERVER_CERTIFICATE"),
                            "true", StringComparison.OrdinalIgnoreCase)
                    };
                cs.ApplicationName = "Passero.Framework.Net48.DependencyProbe";
                cs.ConnectTimeout = 12;
                if (!string.Equals(cs.InitialCatalog, "pubs", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The net48 smoke test only accepts database pubs.");

                using (var connection = new SqlConnection(cs.ConnectionString))
                {
                    connection.Open();
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "SELECT COUNT(*) FROM dbo.authors";
                        var count = Convert.ToInt32(command.ExecuteScalar());
                        if (count < 0)
                            throw new InvalidOperationException("Unexpected row count.");
                    }
                }
                Console.WriteLine("PASS net48 Microsoft.Data.SqlClient read-only pubs connection");
                Ef6ExternalContextSafetyChecks.VerifyNativeTransaction(cs.ConnectionString);
            }

            Console.WriteLine("NET48 DEPENDENCY PROBE: PASS");
            return 0;
        }
        catch (Exception ex)
        {
            // No exception messages: some provider exceptions may contain connection details.
            Console.Error.WriteLine("NET48 DEPENDENCY PROBE: FAIL " + ex.GetType().FullName +
                " Inner=" + (ex.InnerException == null ? "None" : ex.InnerException.GetType().FullName));
            return 1;
        }
    }

    private static void VerifyAssembly(string name)
    {
        var assembly = Assembly.Load(new AssemblyName(name));
        if (!string.Equals(assembly.GetName().Name, name, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected assembly identity.");
        VerifyAssemblyLocation(assembly);
        Console.WriteLine("PASS net48 " + name + " assembly load (version " + assembly.GetName().Version + ")");
    }

    private static void VerifyAssemblyLocation(Assembly assembly)
    {
        // We verify CopyLocal/deployment rather than accidentally accepting a GAC copy.
        string baseDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string location = Path.GetFullPath(assembly.Location);
        if (!location.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Assembly is not deployed in the application output directory.");
    }
}
