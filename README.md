# The Village App

Will host the source code for everything the Village.

Monorepo for The Village App. Current scope: Sprint 1, authentication and user management. See `SPEC.md` for what we're building, `DECISIONS.md` for why it's built this way, and `mvp.md` for the sprint plan.

| Folder | What |
|--------|------|
| `api/` | ASP.NET Core Web API (.NET 11): `Api/`, and the test project `Api.Tests/` |
| `web/` | React + TypeScript web app (Vite) |

## 1. Prerequisites (once per machine, macOS)

```sh
brew install --cask dotnet-sdk           # .NET SDK 11 (asks for your Mac password)
brew install node                        # Node.js 26+ and npm
brew install colima docker docker-compose
mkdir -p ~/.docker && cat ~/.docker/config.json 2>/dev/null
```

`docker compose` needs to find the plugin. If `~/.docker/config.json` doesn't already contain it, add this key:
`"cliPluginsExtraDirs": ["/opt/homebrew/lib/docker/cli-plugins"]`. Then check that everything is installed:

```sh
dotnet --version          # 11.x   (if "command not found", open a new terminal)
node --version            # v26.x
docker compose version
```

## 2. First-time setup (once per clone)

From the repo root:

```sh
cp .env.example .env                 # local settings; git ignores .env
dotnet tool restore                  # installs dotnet-ef (pinned in dotnet-tools.json)
(cd web && npm install)
colima start                         # starts the Docker engine
docker compose up -d --wait          # Postgres 18 on localhost:5432, container "village-db"
(cd api && dotnet ef database update --project Api)   # creates the tables and the 5 roles
```

## 3. Run the app

Use two terminals, both starting at the repo root.

**Terminal 1: API**

```sh
colima start && docker compose up -d --wait     # only after a reboot; harmless otherwise
cd api && dotnet run --project Api
```

It's ready when the log shows `Now listening on: http://localhost:5190`. Check with `curl http://localhost:5190/health`, which should print `Healthy`.

**Terminal 2: web app**

```sh
cd web && npm run dev
```

Open **http://localhost:5173**.

**Sign up and log in**

1. Click **Create an account**. Use a password with 8+ characters, an uppercase letter, a lowercase letter, a number and a symbol.
2. There's no real email yet. Find the line `[DEV EMAIL] Verify email for …` in **terminal 1** and open its link in the browser.
3. Log in, fill in **Set up your profile**, and you'll land on Home.
4. Forgot password works the same way: the reset link appears in terminal 1 as `[DEV EMAIL] Password reset …`.

**Make yourself Admin** (unlocks `GET /api/v1/users` and `PUT /api/v1/users/{id}/roles`): sign up and verify first, then stop the API (Ctrl+C) and start it with your email:

```sh
cd api && Admin__Emails__0=you@example.com dotnet run --project Api
```

Start it this way every time: the API syncs Admins to this list when it starts, so starting without the variable removes your Admin role.

## 4. Run the tests

**API tests** (24). These need the Docker engine running (`colima start`). Each run starts its own throwaway Postgres, so your local data is never touched.

```sh
cd api
dotnet test Api.slnx                                                   # all
dotnet test Api.slnx --filter "FullyQualifiedName~AuthorizationTests"  # one class
dotnet test Api.slnx --filter "FullyQualifiedName~Parent_WithCookie_CannotListUsers"  # one test
```

**Web tests** (39). These don't need the API: they use an in-browser stub.

```sh
cd web
npm test                       # all
npx vitest run -t "logs out"   # tests whose name contains "logs out"
npm run test:watch             # rerun on save
npm run lint && npm run build  # lint, type-check and production build
```

## 5. Everyday database commands

From `api/`:

```sh
dotnet ef migrations add <Name> --project Api --output-dir Data/Migrations   # after changing the model
dotnet ef database update --project Api                                      # apply migrations
docker exec -it village-db psql -U village -d village                        # SQL shell
```

`docker compose down` stops the database and keeps the data. `docker compose down -v` **deletes** all local data.

## 6. Configuration

| Setting | Where it comes from |
|---------|---------------------|
| API (database, CORS, token lifetimes, rate limits, Admins) | `api/Api/appsettings.json` and `appsettings.Development.json`. Override with environment variables such as `Admin__Emails__0=…` (listed in `.env.example`). The API doesn't read `.env`. |
| Web app's API address | `VITE_API_BASE_URL` in the repo-root `.env`. If it's missing, the page says "The Village isn't configured". |
| Local database password | `POSTGRES_PASSWORD` in `.env` (default `village_dev`, local only). |

## 7. Troubleshooting

| Problem | Fix |
|---------|-----|
| `dotnet: command not found` | Open a new terminal, or run `export PATH="/usr/local/share/dotnet:$PATH"`. |
| `Cannot connect to the Docker daemon` | Run `colima start`. |
| API exits at startup with a database connection error | Run `docker compose up -d --wait`. The API needs the database to start. |
| Port 5432 is already in use | Another Postgres is running. Stop it, or change the port mapping in `docker-compose.yml` and the connection string in `appsettings.Development.json`. |
| Can't stay logged in on Safari | Locally the API sends a Secure cookie over plain http; Chrome and Firefox accept that, but Safari may not. Use Chrome or Firefox for local development. |
| `429 Too Many Requests` while testing by hand | The rate limits are per IP (login 10/minute, register 5/hour). Wait, or restart the API to reset them. |
