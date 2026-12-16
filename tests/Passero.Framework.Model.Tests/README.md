# Passero Framework — Model runtime characterization

This test project uses the **production Passero.Framework assembly** via ProjectReference.
It does not change production code or require a live database.

Run on Windows with .NET 8 SDK and repository dependencies restored:

```powershell
dotnet test tests/Passero.Framework.Model.Tests/Passero.Framework.Model.Tests.csproj -c Release
```

The tests characterize:
- ModelBase event ordering and equality suppression
- automatic properties versus SetProperty notifications
- computed properties
- model cloning
- Dapper.Contrib explicit and composite key metadata
- computed-column filtering and table naming

Passing tests establish only these observable behaviors; they do not establish
runtime correctness of database access, ORM adapters, security or Wisej UI.

Known risks outside the immediate scope: hard-coded SqlKata assembly reference in
the core .csproj, divergent key-attribute interpretation, WriteAttribute filtering,
and runtime use of ValidateModelClass.

Do not modify production code as part of characterization. Document a failing
test first, then propose corrective work in a separate pull request.

## Regression coverage (private development repository)

- `Repository<T>.ValidateModelClass()`: accepts subclasses of `ModelBase`,
  rejects constructible POCOs unrelated to `ModelBase`.
- `Utilities.GetModelPropertiesInfo` and `GetModelPropertiesInfoNC`:
  `[Write(true)]` is included; `[Write(false)]` and `[Computed]` are excluded
  when `ExcludeComputed=true`.
- `ORMContextFactory`: verifies Dapper and EF Core selection without connecting
  to a database (routing only, not EF mapping correctness).

The direct runtime probe is built for `net48`, `net8.0`, `net9.0`, `net10.0`.
Run against a target on a Windows workstation with its runtime installed:

```powershell
dotnet run --project tests/Passero.Framework.Model.RuntimeProbe/Passero.Framework.Model.RuntimeProbe.csproj --framework net48 -c Release
dotnet run --project tests/Passero.Framework.Model.RuntimeProbe/Passero.Framework.Model.RuntimeProbe.csproj --framework net10.0 -c Release
```

The SQL Server `pubs` integration probe is separate. It always compiles during CI
and only executes its SELECT-only checks when the database is configured. See
`tests/Passero.Framework.DemoDb.ReadOnlyProbe/README.md`. A green CI job that logs
`SKIPPED` is not evidence of a successful LIVE database integration test.

Pending analysis: repository methods that recognize only DataAnnotations keys,
while the shared metadata helper recognizes Dapper.Contrib keys; composite key
semantics are not covered by CRUD integration tests. No DB-backed CRUD mutations
have been attempted.
