# Passero.Framework — Phase 10: external EF6 / EF Core contexts

**Scope:** \`ORMContextFactory\`, \`PasseroEf6DbContext\`, \`PasseroEfCoreDbContext\`, \`IPasseroDbContext\`. No public repository merge.

## Ownership and state contract

1. **Wrapper-managed EF context:** the adapter itself owns and disposes its native EF context. Connections created from a connection string are managed by EF. An explicit connection supplied to \`ORMContextFactory.Create(ORMType.EntityFramework, IDbConnection)\` is **borrowed**. EF Core's \`UseSqlServer(existingDbConnection)\` and EF6's \`DbContext(existingConnection, contextOwnsConnection: false)\` must not dispose it.
2. **Caller-managed external DbContext:** \`SetDbContext(external)\` and \`DbContextInstance = external\` change the active EF context only; they never transfer ownership or dispose the old/new external instance. \`ResetDbContext()\` or \`SetDbContext(null)\` restores the wrapper; setting \`DbContextInstance = wrapper\` also resets.
3. **Type safety:** the \`DbContextInstance\` setter validates the native EF type instead of silently treating invalid values as \`null\`. \`GetDbContext<T>()\` rejects incompatible types.
4. **Safe switching:** no effective context switch or reset while there is an active adapter-owned native EF transaction **or** an active transaction already started directly by the caller on the current EF context. Re-selecting the same context is idempotent. Once the transaction is finalized/disposed, switching can resume.
5. **Transaction ownership:** \`CurrentTransaction\` exposes the underlying ADO.NET transaction even when started natively by the caller. \`BeginTransaction[Async]\` refuses a nested transaction. \`CommitTransaction\` / \`RollbackTransaction\` only complete transactions begun by this adapter; they reject attempts to complete an externally supplied native EF transaction.
6. **Adapter disposal:** unfinished adapter-owned transactions are rolled back and disposed. External DbContexts and caller-supplied ADO.NET connections remain under caller control. EF Core \`DisposeAsync()\` follows the same contract.
7. **Change tracking:** synchronous and asynchronous \`SaveChanges\` delegate to the active external DbContext, not the internal wrapper. This avoids persisting the wrong change tracker.
8. **Factory argument validation:** Dapper continues to accept any \`IDbConnection\`; EF6/EF Core require a \`DbConnection\` and reject incompatible implementations via \`ArgumentException\` rather than an implicit \`InvalidCastException\`.

## Verification

- Offline .NET 8 xUnit tests cover EF Core external context selection, reset, wrong type, synchronous/asynchronous SaveChanges delegation, borrowed context and connection disposal, and factory argument validation.
- \`tests/Passero.Framework.Net48.DependencyProbe\` covers EF6 selection, reset, wrong type, SaveChanges routing, factory compatibility, borrowed context lifetime, plus optional real native EF6 SQL transaction tests when the existing \`pubs\` smoke test is configured.
- \`tests/Passero.Framework.DemoDb.TransactionalWriteProbe\` tests EF Core native caller-owned and adapter-owned transactions against SQL Server: attempts to commit, rollback or switch another owner's transaction are rejected; adapter disposal releases only its own transaction. No permanent writes are used.

## Known boundaries

- Real EF6 native transaction checks require the configured Windows self-hosted SQL instance. If SQL is not configured, the EF6 offline checks still run, but LIVE verification is skipped.
- EF6 and EF Core are not interchangeable: their native DbContexts and transaction objects cannot be swapped.
- DbContext instances are not thread-safe. A wrapper and its active external context must remain scoped to one unit of work / request; neither the methods nor the tests authorize concurrent use of one DbContext.
- When a caller disposes its external context, the adapter can detach it using \`ResetDbContext\`, but it must not attempt to operate on the disposed instance.

## EF6 SQL Server provider configuration (.NET Framework 4.8)

The EF6 SQL Server integration in this project includes `Microsoft.EntityFramework.SqlServer 6.5.2` for use with `Microsoft.Data.SqlClient`. These are separate components: referencing the NuGet package is **not** sufficient to register its EF6 provider services in every consuming .NET Framework host.

Applications using a `Microsoft.Data.SqlClient.SqlConnection` with EF6 must register both EF6 provider services and the ADO.NET `DbProviderFactory`. The net48 executable probe includes an example in `tests/Passero.Framework.Net48.DependencyProbe/App.config`, based on the official EF6 Microsoft SQL provider documentation. The host application may instead use the documented `MicrosoftSqlDbConfiguration` code-based configuration, before EF6 initializes.

**Do not call `DbConfiguration.SetConfiguration` from Passero.Framework automatically:** EF6 configuration belongs to the host AppDomain and the application may already have its own EF6 configuration and additional providers. This phase updates the integration-test host, not the library's process-global configuration.

The LIVE probe now uses `Microsoft.Data.SqlClient` consistently in both the baseline connection test and the EF6 native transaction tests. It first verifies that `DbProviderFactories.GetFactory("Microsoft.Data.SqlClient")` resolves correctly, then reports a precise failure phase and exception type without logging connection strings or credentials. No permanent SQL changes are made.

References: https://learn.microsoft.com/en-us/ef/ef6/what-is-new/microsoft-ef6-sqlserver and https://www.nuget.org/packages/Microsoft.EntityFramework.SqlServer/6.5.2 .
