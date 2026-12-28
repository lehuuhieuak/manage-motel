# Motel Management MVP

Product scope and architecture are documented in [docs/project-spec.md](docs/project-spec.md)
and [docs/architecture.md](docs/architecture.md).

## Run locally with Aspire

Aspire starts the applications and provisions SQL Server, PostgreSQL, and
RabbitMQ in Docker. Run the commands below from the repository root with the
.NET 10 SDK, Go 1.25 or later, and Node.js 22.22 or later with npm on `PATH`.
Start Docker Desktop with Linux containers and check that `docker version`
reports a running server.

### Configure local passwords

Store the following passwords in the AppHost's .NET User Secrets. Use a
different password for each resource and application account. SQL Server
requires passwords that meet its complexity policy. Keep the same values when
reusing existing volumes because their database and broker accounts persist.

```powershell
$appHost = 'src/ManageMotel.AppHost/ManageMotel.AppHost.csproj'
$parameters = @(
    'sql-password', 'postgres-password', 'rabbit-password',
    'identity-app-password', 'billing-app-password', 'rental-app-password',
    'metering-app-password', 'payment-app-password'
)

foreach ($parameter in $parameters) {
    $password = Read-Host "Password for $parameter" -AsSecureString
    $credential = [System.Net.NetworkCredential]::new('', $password)
    dotnet user-secrets set "Parameters:$parameter" $credential.Password --project $appHost
    if ($LASTEXITCODE -ne 0) { throw "Could not save $parameter" }
}
```

### Start and check the application

```bash
dotnet dev-certs https --trust
npm --prefix src/frontend ci --include=dev
dotnet run --project src/ManageMotel.AppHost --launch-profile https
```

Trust the HTTPS development certificate on first setup. Open the Dashboard URL
printed by AppHost and select **Resources**. Check that `sql-server`, `postgresql`,
and `rabbitmq` are healthy and that the five `*-db-provisioner` resources finish
successfully. Open the `frontend` endpoint to use the React app. The `rabbitmq`
resource also exposes its management UI in the Dashboard.
The frontend proxies `/api` and `/health` requests to the YARP gateway. Press
`Ctrl+C` in the AppHost terminal to stop the local applications.

| Aspire resource | Local HTTP endpoint | Database owned by the service |
| --- | --- | --- |
| `frontend` | Use the URL in the Dashboard | None |
| `gateway` | `http://localhost:5241` | None |
| `identity-service` | `http://localhost:8001` | SQL Server `identity_db` |
| `billing-service` | `http://localhost:8002` | SQL Server `billing_db` |
| `rental-service` | `http://localhost:8003` | SQL Server `rental_db` |
| `metering-service` | `http://localhost:8004` | PostgreSQL `metering_db` |
| `payment-service` | `http://localhost:8005` | PostgreSQL `payment_db` |

The gateway and all five backend services expose `GET /health/live` and
`GET /health/ready`. Identity, Billing, Rental, Metering, and Payment each probe
their own database on `/health/ready`. With the database running, both endpoints
return HTTP 200. If the database stops while the service keeps running, liveness
remains 200 and readiness returns 503. Readiness returns to 200 when the service
can connect again. The curl command follows redirects to local HTTPS endpoints.

```bash
for port in 8001 8002 8003 8004 8005; do
  for probe in live ready; do
    url="http://localhost:${port}/health/${probe}"
    printf '%s\n' "$url"
    curl -sSL -w '\nHTTP %{http_code}\n' "$url"
  done
done
```

To check the frontend proxy, open `/health/ready` on the frontend URL shown in the
Dashboard. The response comes from the Gateway. If a listed port is in use,
free it before restarting AppHost.

### Restart and reset local infrastructure

AppHost gives each service a connection to its own database. The provisioners
create the application accounts and verify their connections. Each service owns
its schema and migrations. AppHost supplies upstream URLs to YARP and the gateway
URL to Vite.

To restart, stop AppHost with `Ctrl+C` and run the same start command again.
The following volumes retain state across restarts.

| Docker volume | State retained |
| --- | --- |
| `manage-motel-local-sqlserver` | SQL Server databases, rows, and logins |
| `manage-motel-local-postgresql` | PostgreSQL databases, rows, and roles |
| `manage-motel-local-rabbitmq` | Broker configuration and durable queue data. Messages must be published as persistent to survive a restart. |

To reset, first stop AppHost and wait for its containers to disappear from
Docker. Container cleanup can continue briefly after AppHost stops.
**Removing these volumes permanently deletes the project's local database and
broker data.** Remove them only when you want to start with empty storage.

```powershell
docker volume rm manage-motel-local-sqlserver manage-motel-local-postgresql manage-motel-local-rabbitmq
```

If Docker reports a volume in use, identify the stopped container still attached
to that project volume and remove that container before retrying. Start AppHost
again to recreate the volumes, five databases, and application accounts. User
Secrets are stored separately and remain available after the reset.

## Build the repository

Install these tools and make them available on `PATH` in the shell running the build:

- Bash (Git Bash on Windows, or Bash on Linux/macOS).
- A .NET SDK supporting `net10.0` projects and `.slnx` solutions.
- Go compatible with the service modules and their dependencies.
- Node.js compatible with Vite and npm.

From the repository root:

```bash
bash scripts/build.sh
```

The default .NET configuration is `Release`. For a development build:

```bash
bash scripts/build.sh Debug
```

The script resolves paths relative to itself, so it can also be invoked from
another directory using its absolute path. On Windows, run it in Git Bash with
the Windows .NET, Go, Node.js, and npm tools on `PATH`. If using WSL instead,
install these tools inside WSL.

The build runs these steps in order and stops with a nonzero exit code when a
step fails:

1. Build `src/ManageMotel.AppHost/AppHost.slnx`, including AppHost, Gateway,
   ServiceDefaults, LocalProvisioner, Identity, Rental, and Billing. `dotnet build`
   restores NuGet dependencies automatically.
2. Build the Metering and Payment Go executables. Go downloads missing modules;
   `-mod=readonly` prevents automatic edits to `go.mod`.
3. Run `npm ci --include=dev --no-audit --no-fund` in `src/frontend`, then
   `npm run build` to type-check and produce the production bundle. `npm ci`
   replaces `node_modules` using `package-lock.json`; development dependencies
   are included because the frontend build needs TypeScript and Vite.

Network access is needed when dependencies are not cached. Keep the frontend
lockfile and both services' `go.sum` files in source control.

| Application | Build output |
| --- | --- |
| .NET projects | Each project's `bin/Release/<target-framework>/` (or `bin/Debug/`) |
| Metering | `artifacts/go/metering` (`metering.exe` on Windows) |
| Payment | `artifacts/go/payment` (`payment.exe` on Windows) |
| React frontend | `src/frontend/dist/` |

Go binaries target the current platform unless `GOOS` and `GOARCH` are set.
Generated build outputs are git-ignored. This script compiles applications; it
does not start Aspire, containers, services, or database migrations, and it does
not run tests or publish deployment artifacts.

For frontend-specific commands, see [src/frontend/README.md](src/frontend/README.md).
