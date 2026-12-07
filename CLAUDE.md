# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project state

The Village App is a monorepo that so far holds only a skeleton: no features yet. `mvp.md` is the sprint plan; `SPEC.md` is the source of truth for Sprint 1 (auth & user management): user stories, roles (Parent / Mentor / Specialist / Moderator / Admin; Mentor and Specialist need Admin approval via `role_requests`; "unverified" is a user status, not a role), API endpoints under `/api/v1`, and DB tables. Its "Decisions" section records settled choices (one community with no village entity, parent-managed child profiles for under-10s with one managing parent per family, own ASP.NET Core Identity + JWT, PostgreSQL, Azure Communication Services, web first with mobile later).

## Commands

The .NET SDK lives in `/usr/local/share/dotnet`; if `dotnet` is not found, prefix commands with `export PATH="/usr/local/share/dotnet:$PATH"`.

API (run from `api/`):
- `dotnet run --project Api`: serves http://localhost:5190 (port set in `Api/Properties/launchSettings.json`)
- `dotnet build Api.slnx` / `dotnet test Api.slnx`
- Single test: `dotnet test Api.slnx --filter "FullyQualifiedName~HealthEndpointTests"`

Database (local Postgres 18 in Docker via Colima; connection string in `Api/appsettings.Development.json`):
- `colima start`, then `docker compose up -d --wait` from the repo root (container `village-db`)
- From `api/`: `dotnet ef database update --project Api`; new migration: `dotnet ef migrations add <Name> --project Api --output-dir Data/Migrations`. `dotnet-ef` is a local tool (`dotnet tool restore`).

Web (run from `web/`):
- `npm run dev` (http://localhost:5173), `npm run build` (runs `tsc -b` type-check first, then `vite build`), `npm run lint` (oxlint, not ESLint)

## Architecture

- `api/`: .NET 11, solution in the new `.slnx` format.
  - `Api/` is a minimal-API app (top-level statements in `Program.cs`, no controllers). Only `/health` exists, via `AddHealthChecks`/`MapHealthChecks`.
  - `Api/Data/`: EF Core + Npgsql. `AppDbContext` extends `IdentityDbContext` with Guid keys and remaps Identity's tables to SPEC.md names (`users`, `roles`, `user_roles`, ...); everything is snake_case via `UseSnakeCaseNamingConvention()`, so check generated names for digits (e.g. `KeptAfter10At` needed an explicit `HasColumnName`). Identity's `access_failed_count`/`lockout_end` replace SPEC's `failed_logins`/`locked_until`; set both `email_confirmed` and `email_verified_at` on verification. Enums are stored as strings.
  - `Api.Tests/` is xUnit with integration tests through `WebApplicationFactory<Program>` (Microsoft.AspNetCore.Mvc.Testing), which boots the real app in memory.
- `web/`: React 19 + TypeScript 7 + Vite 8. `src/App.tsx` is a placeholder.
- Config: one root `.env.example`. API settings use ASP.NET's `Section__Key` env var form (e.g. `ConnectionStrings__Default`, `Jwt__SigningKey`). Only `VITE_*` vars reach the browser. Nothing loads a root `.env` yet: .NET doesn't read `.env` files natively, and Vite looks in `web/`, so wiring that up is part of the first feature that needs config.
- Planned infra (Sprint 0 in `mvp.md`, not built yet): Azure, Terraform, API gateway, GitHub CI/CD.
