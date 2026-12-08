# SecretSanta

SecretSanta is a .NET 10 application composed of a Blazor Server frontend, an
ASP.NET Core API, and PostgreSQL. Docker Compose is the canonical way to run the
complete stack; .NET Aspire remains available as an optional local-development
orchestrator.

## Architecture

```text
Browser -> SecretSanta.Web -> SecretSanta.ApiService -> PostgreSQL
```

Compose also runs a one-shot `migrate` service before starting the API. Database
schema changes are therefore applied once, rather than by every API instance.

## Quick start

Prerequisites: Git and Docker with Compose v2.

```bash
git clone https://github.com/70Null07/SecretSanta.git
cd SecretSanta
cp .env.example .env
```

Set a database password and a cryptographically random JWT key of at least 32
bytes in `.env`, then start the stack:

```bash
docker compose up --build
```

Open <http://localhost:8080>. Change `WEB_PORT` in `.env` if that port is in use.
PostgreSQL and the API are available only on the internal Compose network.

## Game management and automatic starts

Organizers and administrators can remove participants from the game page **before
the draw**. A confirmation explains that the participant's wishes for that game
are removed as well; their account and other games remain. The organizer cannot
be removed. This is removal, not a ban: someone with the invitation link can join
again while the game is still open. After the draw, membership, game settings and
assignments are immutable.

The create-game form includes an optional automatic start date and time. The
game settings form can reschedule or clear it before the draw. Dates are entered
and displayed in the **browser's time zone**, identified next to the field, and
stored in UTC. The API checks deadlines every 30 seconds; the browser can be
closed. Overdue games are picked up after an API restart. With fewer than two
participants a game stays open until another participant joins, or an organizer
changes/cancels its schedule. A game with no date starts manually. The game page
refreshes its status every 15 seconds while open.

Manual starts, automatic starts, joining, removal and game edits use PostgreSQL
row locks and transactions. Multiple API instances cannot draw the same game
twice or change the participant set halfway through a draw.

## Administration

The **Administration** navigation item and `/admin` page are available to
administrators. They provide:

- Searchable, paginated lists of all users and games.
- Editing of display names, full names, email, administrator access and account
  blocking. Password hashes are never returned.
- Setting a new password in the user edit dialog (8–200 characters). Leave it
  blank to keep the current password. Existing JWTs remain valid until expiry;
  no password or password hash is returned by the API.
- Game settings, schedules, invitations, participant removal and manual starts
  through the game page.
- Game deletion with confirmation, including its memberships, invitations,
  wishes and assignments. User accounts remain.

An administrator does not gain access to other participants' secret recipients.
Blocking revokes API access on the next request, including requests using an
already issued token. Role changes also take effect without a new token. Blocking
does not silently remove someone from existing games; remove them separately
before the draw if needed. Administrators cannot block or demote themselves, and
at least one active administrator must remain.

### Assign the first administrator

No registered user is automatically an administrator. To bootstrap an existing
deployment after applying the new migration:

1. Register/sign in with the account you want to make administrator.
2. In that browser's developer console, read its numerical ID:
   `localStorage.getItem("userId")`.
3. Set `ADMIN_USER_ID=<that ID>` in the deployment's `.env` and recreate the API:

   ```bash
   docker compose up -d --no-deps --force-recreate api
   ```

4. Reload the website; **Administration** appears in the navigation. Set
   `ADMIN_USER_ID=0` again after the successful bootstrap.

The setting maps to `Admin:BootstrapUserId` for Aspire/other hosts. It promotes
only an existing, unblocked account and only when no active administrator exists.
An invalid ID in that situation stops API startup with an explicit configuration
error. Additional administrators are managed in the admin page. Concurrent
bootstrap/role updates are serialized in PostgreSQL.

The additive `202612050001_GameAdministration` migration adds the date and account
flags. Existing games keep manual starts and existing users start without admin
rights. Deploy with the usual one-shot migration job before updating the API.

## Service reference

- `postgres`: PostgreSQL 18 with a readiness check and the `postgres_data` volume.
- `migrate`: applies committed EF Core migrations and exits.
- `api`: ASP.NET Core API; waits for successful migrations.
- `web`: Blazor Server frontend and the only published application endpoint. Its
  Data Protection key ring is stored in the `web_dataprotection` volume so that
  antiforgery tokens and other protected data survive container replacement.

Useful commands:

```bash
docker compose ps
docker compose logs -f migrate api web
docker compose down
```

`docker compose down` keeps database data and Data Protection keys. `docker
compose down -v` permanently deletes both named volumes; browsers with cookies
issued before the key volume was deleted may need to reload once to receive a
new antiforgery token.

## Database migrations

Create a migration after changing `AppDbContext`:

```bash
dotnet tool restore --tool-manifest SecretSanta.ApiService/dotnet-tools.json
dotnet ef migrations add <Name> \
  --project SecretSanta.ApiService/SecretSanta.ApiService.csproj \
  --startup-project SecretSanta.ApiService/SecretSanta.ApiService.csproj
```

Review generated SQL before deployment:

```bash
dotnet ef migrations script --idempotent \
  --project SecretSanta.ApiService/SecretSanta.ApiService.csproj \
  --startup-project SecretSanta.ApiService/SecretSanta.ApiService.csproj
```

Production deployments must run one migration job before rolling out the API.
Do not enable automatic `Database.Migrate()` calls in production API replicas.

## Backup and restore

Create a custom-format backup outside the container:

```bash
docker compose exec -T postgres pg_dump \
  -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc > secretsanta.dump
```

Use the restore script to stop application traffic, recreate the target database,
restore the dump, validate connectivity, and restart only the application services
that were running before the restore:

```bash
CONFIRM_RESTORE=YES ./ops/restore-postgres.sh secretsanta.dump
```

Store backups away from the Docker host and regularly test restoration into a
separate database.

## Aspire development

Developers with the .NET 10 SDK, Docker, and the Aspire workload/tooling can run:

```bash
dotnet run --project SecretSanta.AppHost/SecretSanta.AppHost.csproj
```

The API applies committed migrations automatically only in `Development`, where
Aspire runs a single instance. Production continues to use the dedicated migration
job.

Configure `Jwt:Key` through API user secrets; never commit signing keys:

```bash
dotnet user-secrets set "Jwt:Key" "<at-least-32-byte-random-key>" \
  --project SecretSanta.ApiService/SecretSanta.ApiService.csproj
```

## Verification

```bash
dotnet restore SecretSanta.slnx
dotnet build SecretSanta.slnx --configuration Release --no-restore
dotnet test SecretSanta.slnx --configuration Release --no-build
node tests/browser-time.cjs
docker compose config --quiet
docker compose build
```

CI additionally starts the complete Compose stack against a fresh PostgreSQL
volume and requires the Web/API health dependency chain to become ready.
It then runs `tests/game-administration.py` against that disposable database:
authorization, bootstrap, token revocation, participant removal, concurrent draws,
UTC schedules, restart recovery and deletion cascades. These integration checks
modify data and restart the API; run them only on a disposable stack with
`SECRETSANTA_RUN_INTEGRATION_TESTS=1`.

Health endpoints are available at `/alive` for process liveness and `/health`
for readiness. API readiness includes its PostgreSQL connection.

## Production notes

- Supply passwords and the JWT key from the deployment platform's secret store.
- Use immutable image tags and run exactly one migration job per deployment.
- Do not expose PostgreSQL publicly.
- Terminate HTTPS at the hosting platform or a deliberately configured reverse
  proxy, and trust forwarded headers only from that proxy.
- Configure resource limits, off-host backups, log collection, and a graceful
  shutdown window appropriate to the target platform.

## Single-server production deployment

Production uses pre-built immutable images from GHCR and file-backed Docker
secrets. Create a directory outside the repository and use the filenames from
`deploy/secrets.example`. File-backed Compose secrets retain their host numeric
ownership and permissions, so each secret must be readable by the UID of the
container that consumes it. Keep the directory root-owned and non-listable, and
make the individual files `0400` and owned by the relevant container UID.

```bash
sudo install -d -m 0711 /opt/secretsanta/secrets
sudo install -d -m 0700 /opt/secretsanta/backups
sudo cp deploy/secrets.example/*.example /opt/secretsanta/secrets/
# Rename the three files and replace every placeholder. Then obtain the UIDs
# from the exact images being deployed and assign each secret to its consumer:
API_UID="$(docker run --rm --entrypoint id ghcr.io/70null07/secretsanta-api:$APP_VERSION -u)"
POSTGRES_UID="$(docker run --rm --entrypoint id postgres:18 -u postgres)"
sudo chown "$API_UID" /opt/secretsanta/secrets/ConnectionStrings__Default \
  /opt/secretsanta/secrets/Jwt__Key
sudo chown "$POSTGRES_UID" /opt/secretsanta/secrets/postgres_password
sudo chmod 0400 /opt/secretsanta/secrets/*
```

Configure `.env` with `SECRETS_DIR=/opt/secretsanta/secrets`, a release
`APP_VERSION` (a `v*` tag or `sha-*` tag published by CI), and the non-secret
PostgreSQL/JWT settings. Deploy in this order:

```bash
docker compose -f compose.yaml -f compose.production.yaml pull
docker compose -f compose.yaml -f compose.production.yaml up -d postgres
docker compose -f compose.yaml -f compose.production.yaml run --rm migrate
docker compose -f compose.yaml -f compose.production.yaml up -d api web
docker compose -f compose.yaml -f compose.production.yaml ps
```

Only Web is published on the host. API and PostgreSQL use the internal backend
network. The base Compose configuration uses a persistent Data Protection key
volume; the production overlay adds read-only application filesystems, dropped
Linux capabilities, bounded Docker logs, and graceful shutdown periods. Until a
domain is available, expose Web only on a trusted network or behind a VPN. Do
not send credentials over public plain HTTP. Add an HTTPS reverse proxy and
forwarded-header allow-list before public Internet exposure.

### Secrets

The API reads `/run/secrets` with the ASP.NET Core key-per-file provider. A
double underscore in a filename represents a configuration section delimiter.
The PostgreSQL image reads its password through `POSTGRES_PASSWORD_FILE`.
Secret files survive application container recreation because they live on the
host, but they must also be backed up separately in encrypted form. Never copy
them into an image or commit them to Git.

### Six-hour RPO backup policy

`ops/backup-postgres.sh` creates a custom-format dump, verifies that PostgreSQL
can read its catalog, writes a SHA-256 checksum, and retains 14 days by default.
Install `ops/secretsanta-backup.cron` on the Docker host to run it every six
hours. Copy each completed dump and checksum to encrypted storage outside the
Docker host; a local dump alone does not satisfy disaster recovery requirements.

The supplied schedule is a root crontab because it needs access to the
root-owned backup directory, `/var/log`, and the Docker daemon. Install it with
`sudo crontab ops/secretsanta-backup.cron`; do not install it as the ordinary
deployment user's crontab.

```bash
BACKUP_DIR=/opt/secretsanta/backups ./ops/backup-postgres.sh
```

Test restoration at least monthly into an isolated environment:

```bash
CONFIRM_RESTORE=YES ./ops/restore-postgres.sh \
  /opt/secretsanta/backups/secretsanta-YYYYMMDDTHHMMSSZ.dump
```

Restoration is destructive for the selected database. The script stops API and
Web traffic before dropping and recreating the database and validates the restored
database. It always leaves application traffic stopped. After it completes, check
migration history, select and deploy an application image compatible with the
restored schema, and only then start API and Web and execute the registration,
login, game, invitation, gift, and draw smoke scenarios. The
recovery target is RTO 24 hours and RPO 6 hours. Record every restore drill,
including duration and the newest restored transaction time.

### Upgrade and rollback

Before every schema change, create and copy an off-host backup. Pull a specific
immutable release, run exactly one migration job, then update API and Web and
wait for readiness. Roll back only application images when the previous release
is compatible with the migrated schema. Use additive expand/contract migrations
so the previous application remains usable during the rollback window. For a
destructive incompatible schema change, prefer a forward fix or a rehearsed
database restore, explicitly accounting for data written after the backup.

