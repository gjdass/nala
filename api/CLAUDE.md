# Nala API (.NET)

## Commands

Run from `api/`. Follow the [unit-only testing rule](../CLAUDE.md#implementation-verification).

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

- Unit-test Core services using fake or mocked repositories.
- The `Nala.Tests` project has a root NUnit setup fixture that starts PostgreSQL through Docker. A test filter still runs that fixture. Use an isolated unit-test runner that excludes the fixture, or report that the API unit tests could not be run independently. Run the mixed suite only on an explicit request from the user.
