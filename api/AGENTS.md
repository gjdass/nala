# Nala API (.NET)

## Commands

Run from `api/`. Follow the [unit-only testing rule](../AGENTS.md#implementation-verification).

| What | Command |
|---|---|
| Restore local tools (`dotnet-ef`) | `dotnet tool restore` |
| Build | `dotnet build` |
| Lint (format check) | `dotnet format --verify-no-changes` |
| Run | `ConnectionStrings__Nala="Host=localhost;Port=5432;Database=nala;Username=…;Password=…" dotnet run --project Nala.Api` |
| Add a migration | `dotnet ef migrations add <Name> -p Nala.Sql -s Nala.Sql -o Migrations` |

- The connection string comes only from the `ConnectionStrings__Nala` environment variable; the API refuses to start without it.
- Email (optional): `Smtp__Host`, `Smtp__Port`, `Smtp__Username`, `Smtp__Password`, `Smtp__From`, `Smtp__Security` and `Nala__PublicUrl` (compose maps them from `SMTP_*` / `NALA_PUBLIC_URL`). Off when `Smtp__Host` is empty; when it is set, `EmailOptions.Load` refuses to start on a missing/invalid sender or public URL. Emails go through `IEmailOutbox` (Core) and are sent in the background (`EmailDispatcher`, MailKit); tests replace `IEmailSender`, and `SmtpEmailSenderTests` uses a Mailpit container.
- Pending migrations are applied at startup. `dotnet ef` uses `DesignTimeDbContextFactory` in `Nala.Sql`, so generating a migration needs no database.
- Docker: `api/Dockerfile` (SDK build → ASP.NET runtime, non-root, port 8080). `Nala.Tests` is not in the image. The runtime image must ship `tzdata`: [trends](../docs/product/reporting.md) resolve IANA time zones; `aspnet:10.0` (Ubuntu) does.
- Health: `GET /api/health` → 200 `{"status":"ok"}`, or 503 `{"status":"unavailable"}` when the database is unreachable.

## Solution structure

| Project      | Role                                                                        | References          |
|--------------|-----------------------------------------------------------------------------|---------------------|
| `Nala.Api`   | ASP.NET Core host: controllers/endpoints, DTOs, DI wiring, auth, startup    | `Nala.Core`, `Nala.Sql` |
| `Nala.Core`  | Domain entities, business logic/services, repository interfaces             | nothing             |
| `Nala.Sql`   | EF Core `DbContext`, entity configurations, migrations, repository implementations (Npgsql) | `Nala.Core` |
| `Nala.Tests` | Unit and integration tests (NUnit)                                          | all                 |

Dependency rule: `Nala.Core` has no dependency on EF Core, ASP.NET or any infrastructure. Business rules go in Core, not in controllers or the DbContext.

## Conventions

- Controllers stay thin: validate input, map DTO ↔ domain, call a Core service.
- Never expose EF entities directly over HTTP. Use DTOs.
- Entity configuration uses `IEntityTypeConfiguration<T>` classes in `Nala.Sql`, not data annotations on Core entities.
- Every schema change goes through an EF migration committed with the change. Migrations are applied at startup.
- **Backup scripts:** for every new migration, review `scripts/db-backup.sh` and `scripts/db-restore.sh`. Update them if the migration changes what is dumped or how it is restored. Report what you reviewed and any changes in the reply and commit message. Run a backup/restore rehearsal only on an explicit request from the user.
- Store timestamps in UTC (`timestamptz`) and let the client handle local-time display.
- Configuration (connection string, etc.) comes from environment variables.

## Tests

Keep a single NUnit project. Give each fixture exactly one class-level category. Run `dotnet test --filter TestCategory=Unit` from `api/` for the unit suite. Narrow it with a quoted filter such as `'TestCategory=Unit&FullyQualifiedName~TrendRangeTests'`. No Docker, database connection string or API host is needed. See [all selections](../CONTRIBUTING.md#running-api-tests).

- **Unit** covers rules and service behavior. Prefer real services with the [existing repository fakes](Nala.Tests/Support) or mocks at existing interfaces. Exercise input permutations here. Keep fixtures outside the Postgres namespace.
- **Component** covers HTTP binding, status codes, JSON, cookies and authorization. Use a fresh [ComponentApiFactory](Nala.Tests/Support/ComponentApiFactory.cs) per case. It uses production routes with in-memory repositories. Use synthetic settings and replace external services. Keep a representative HTTP assertion for each contract.
- **Postgres** covers provider queries, constraints, committed transactions, migrations and workflows requiring real storage. Use `Nala.Tests.Postgres.Sql` or `Nala.Tests.Postgres.Api`. [SharedPostgres](Nala.Tests/SharedPostgres.cs) owns the disposable server and shared schema. Keep these tests serial. In repository setup call `await TestDatabase.CreateAsync()` once and reuse the returned context factory. The helper resets the existing database. For API tests inherit `PostgresApiTest` and use `TestDatabase.ConnectionString` after reset. Seed only the mutable data the case needs. Never aim reset code at configured databases.
- Reserve `TestDatabase.MigrateAsync` and fresh databases for migration or empty-schema checks. A test that stops its server must own it. Explain the exception in the fixture. Keep shared setup scoped to the Postgres namespace.
- **Integration** covers other infrastructure such as SQLite and Mailpit. Scope resources to the fixtures that need them.

The [local execution rules](../AGENTS.md#implementation-verification) still apply. Agents need explicit authorization for component tests, database or other integration tests and the full suite, including when a host runs in-process. CI runs every group.
