# The Village App

Will host the source code for everything the Village.

Monorepo for The Village App. Current scope: Sprint 1, authentication and user management (see `SPEC.md` and `mvp.md`).

| Folder | What |
|--------|------|
| `api/` | ASP.NET Core Web API (.NET 11): `Api/` and the xUnit test project `Api.Tests/` |
| `web/` | React + TypeScript frontend (Vite) |

## Prerequisites

- .NET SDK 11 (`brew install --cask dotnet-sdk`)
- Node.js 26+ and npm
- A Docker engine for the local database, e.g. Colima (`brew install colima docker docker-compose`)

## Setup

```sh
cp .env.example .env    # fill in values; never commit .env
dotnet tool restore     # installs dotnet-ef from dotnet-tools.json
cd web && npm install
```

## Database (local PostgreSQL)

```sh
colima start                     # Docker engine (after each reboot)
docker compose up -d --wait      # postgres:18 on localhost:5432 (db/user: village)
cd api
dotnet ef database update --project Api                                        # apply migrations
dotnet ef migrations add <Name> --project Api --output-dir Data/Migrations     # after changing the model
docker exec -it village-db psql -U village -d village                          # SQL shell
```

## API

```sh
cd api
dotnet run --project Api                 # http://localhost:5190, health check at /health
dotnet build Api.slnx
dotnet test Api.slnx                     # all tests (needs Docker running: each run starts a throwaway Postgres)
dotnet test Api.slnx --filter "FullyQualifiedName~AuthorizationTests"    # one test class
```

The API needs the database at startup (it syncs Admins from `Admin:Emails`). To make yourself Admin locally,
register and verify, then restart with `Admin__Emails__0=you@example.com`. Verification and reset links are
written to the API log as `[DEV EMAIL]` lines until email sending is wired up.

API endpoints live under `/api/v1` (see `SPEC.md`): `/auth/*` (register, verify-email, login, refresh, logout,
forgot-password, reset-password), `/users/me`, and Admin-only `/users` and `/users/{id}/roles`.

## Web

```sh
cd web
npm run dev        # http://localhost:5173
npm run build      # type-check (tsc) and production build
npm run lint       # oxlint
npm test           # Vitest + Testing Library (npm run test:watch to rerun on save)
npx vitest run -t "logs out"   # tests whose name matches
```

The web app calls the API at `VITE_API_BASE_URL`, read from the repo-root `.env` (copy `.env.example`;
the default is `http://localhost:5190`), so start the database and API first. Verification and reset links
appear in the API log as `[DEV EMAIL]` lines; open them in the browser. The page tests use an in-browser
stub instead (`src/api/stubAuthApi.ts`). Colors, fonts and spacing live only in `src/theme.css`.
