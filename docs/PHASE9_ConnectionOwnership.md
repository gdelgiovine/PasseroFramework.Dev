# Phase 9 — ADO.NET connection and transaction ownership

**Target branch:** `test/model-runtime-characterization`  
**Scope:** connection and transaction lifetime for legacy `DbContext`, Dapper and `TransactionScope`. EF external context mutation is part of Phase 10.

## Ownership contract

| Entry point | Connection owner | Transaction owner | Behavior |
| --- | --- | --- | --- |
| `ORMContextFactory.Create(Dapper, connectionString)` | `DapperDbContext` | `DapperDbContext` when `BeginTransaction` is used | Context closes/disposes its connection; rolls back unfinished transaction |
| `ORMContextFactory.Create(Dapper, existingConnection)` | Caller | `DapperDbContext` when `BeginTransaction` is used | Context neither closes nor disposes caller connection; rolls back unfinished context-created transaction |
| `new DapperDbContext(connection, ownsConnection)` | According to explicit flag | Context-created transactions | Caller controls connection ownership explicitly |
| `DbContext.Init()` (legacy) | Legacy context | Legacy context for `BeginTransaction` | Owns new connection; replacement releases previous **owned** connection |
| `DbContext.DbConnection = external` (legacy) | Caller | N/A | Borrowed; replacement and disposal do not close/dispose the external connection |
| `DbContext.DbTransaction = external` (legacy) | N/A | Caller | Borrowed; legacy `CommitTransaction` / `RollBackTransaction` refuse to complete it, and context disposal does not rollback/dispose it |
| `DbContext.BeginTransaction()` (legacy) | No change | Legacy context | Owns and completes the created transaction, clears repository references |
| `new TransactionScope(existingConnection)` | Caller | `TransactionScope` | Scope never disposes the connection; commit/rollback/dispose applies to its created transaction |

## Failure behavior

- `Init()` opens a replacement before adopting it; a failed create/open/bind does not destroy a prior borrowed or owned connection.
- An active legacy transaction blocks connection replacement and nested `BeginTransaction`.
- Repository ViewModel references follow the selected connection and transaction. Binding failure rolls back the references successfully changed before publishing a new context state.
- `DapperDbContext` rejects unsupported `DbContextInstance` substitution instead of silently ignoring it.
- Dapper operations after `Dispose()` fail immediately rather than continuing through a borrowed connection.
- Disposing a context rolls back and disposes **only context-created transactions**. Callers retain responsibility for externally supplied transactions.

## EF6 and EF Core review boundary (Phase 10)

- `ORMContextFactory` constructs EF6 with `contextOwnsConnection: false` for a supplied connection; EF Core uses the supplied `DbConnection` in `UseSqlServer`.
- `SetDbContext`, `DbContextInstance`, `ResetDbContext`, EF-native transactions and the lifetime of externally supplied EF contexts require their own tests and fixes.
- The EF Core factory cast from `IDbConnection` to `DbConnection` should report a clear argument error for incompatible implementations.
- Do not infer that Phase 9 certifies disposal or external-context transaction behavior for EF adapters.

## Verification

All new characterized tests are offline with recording `IDbConnection` and `IDbTransaction` implementations. The branch workflow is configured with `runs-on: [self-hosted, Windows]` for all jobs; the SQL LIVE suite uses temporary data and rollback.
