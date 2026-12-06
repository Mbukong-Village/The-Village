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

## Setup

```sh
cp .env.example .env    # fill in values; never commit .env
cd web && npm install
```

## API

```sh
cd api
dotnet run --project Api                 # http://localhost:5190, health check at /health
dotnet build Api.slnx
dotnet test Api.slnx                     # all tests
dotnet test Api.slnx --filter "FullyQualifiedName~HealthEndpointTests"   # one test class
```

## Web

```sh
cd web
npm run dev        # http://localhost:5173
npm run build      # type-check (tsc) and production build
npm run lint       # oxlint
```
