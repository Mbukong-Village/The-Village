# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project state

The Village App is a monorepo that so far holds only a skeleton: no features yet. `mvp.md` is the sprint plan; `SPEC.md` is the source of truth for Sprint 1 (auth & user management): user stories, roles (Parent / Mentor / Specialist / Moderator / Admin; Mentor and Specialist need Admin approval via `role_requests`; "unverified" is a user status, not a role), API endpoints under `/api/v1`, and DB tables. Its "Decisions" section records settled choices (one community with no village entity, parent-managed child profiles for under-10s with one managing parent per family, own ASP.NET Core Identity + JWT, PostgreSQL, Azure Communication Services, web first with mobile later).

## Commands

The .NET SDK lives in `/usr/local/share/dotnet`; if `dotnet` is not found, prefix commands with `export PATH="/usr/local/share/dotnet:$PATH"`.

API (run from `api/`):
- `dotnet run --project Api`: serves http://localhost:5190 (port set in `Api/Properties/launchSettings.json`)
- `dotnet build Api.slnx` / `dotnet test Api.slnx`
- Single test class: `dotnet test Api.slnx --filter "FullyQualifiedName~AuthorizationTests"` (tests need Docker/Colima running)

Database (local Postgres 18 in Docker via Colima; connection string in `Api/appsettings.Development.json`):
- `colima start`, then `docker compose up -d --wait` from the repo root (container `village-db`)
- From `api/`: `dotnet ef database update --project Api`; new migration: `dotnet ef migrations add <Name> --project Api --output-dir Data/Migrations`. `dotnet-ef` is a local tool (`dotnet tool restore`).

Web (run from `web/`):
- `npm run dev` (http://localhost:5173), `npm run build` (runs `tsc -b` type-check first, then `vite build`), `npm run lint` (oxlint, not ESLint)
- `npm test` (Vitest, jsdom); one test: `npx vitest run -t "<name>"`

## Architecture

- `api/`: .NET 11, solution in the new `.slnx` format.
  - `Api/` is a minimal-API app (top-level statements in `Program.cs`, no controllers). Endpoints are grouped in `Endpoints/*.cs` as `Map…Endpoints()` extension methods under `/api/v1`, plus `/health`.
  - `Api/Auth/`: `AddVillageAuth()` wires ASP.NET Core Identity via `AddIdentityApiEndpoints` (cookie scheme for web via `?useCookies=true`, opaque bearer/refresh tokens for mobile; the default scheme accepts both), password/lockout rules, CORS from `Cors:AllowedOrigins`, per-IP rate-limit policies (`RateLimitSettings` names, applied with `RequireRateLimiting`), and authorization policies in `Policies` (`AdminOnly`, `ParentOnly`). Login, refresh and logout are hand-written (not `MapIdentityApi`) because registration needs date of birth and role.
  - Admin is never granted through the API: `AdminRoster` syncs the Admin role to the `Admin:Emails` config list on startup (so the app needs the DB to start) and on email verification. `PUT /users/{id}/roles` replaces every role except Admin.
  - Emails go through `IEmailSender<User>`; `LogEmailSender` logs the links (dev stand-in for Azure Communication Services).
  - `Api/Data/`: EF Core + Npgsql. `AppDbContext` extends `IdentityDbContext` with Guid keys and remaps Identity's tables to SPEC.md names (`users`, `roles`, `user_roles`, ...); everything is snake_case via `UseSnakeCaseNamingConvention()`, so check generated names for digits (e.g. `KeptAfter10At` needed an explicit `HasColumnName`). Identity's `access_failed_count`/`lockout_end` replace SPEC's `failed_logins`/`locked_until`; set both `email_confirmed` and `email_verified_at` on verification. Enums are stored as strings.
  - `Api.Tests/` is xUnit integration tests. `Infrastructure/ApiFactory` (a `WebApplicationFactory<Program>`, shared via the `[Collection("api")]` fixture) starts one Testcontainers Postgres per run, applies migrations, sets config with `UseSetting` (Admin email, CORS origin, high rate limits), and swaps in `CapturedEmails` so tests can follow verify/reset links. Use `factory.CreateApiClient()` (HTTPS base address, needed for the Secure cookie) and the `TestApi` helpers (`CreateUserAsync`, `CookieClientAsync`, `BearerClientAsync`); use unique emails (`TestApi.NewEmail()`) since tests share one database. Tests that need different settings use `factory.WithWebHostBuilder(...)`.
- `web/`: React 19 + TypeScript 7 + Vite 8 + React Router 8 (`router.tsx` exports `routes`, reused by tests with `createMemoryRouter`).
  - All API access goes through the `AuthApi` interface in `src/api/authApi.ts`. `src/api/apiClient.ts` is the only file that calls `fetch` (cookies via `credentials: 'include'`, login with `?useCookies=true`, problem+json → `ApiError`, 401 on `/users/me` → `null`). `authApi` uses it everywhere except `MODE === 'test'`, where it is `stubAuthApi` (an in-browser fake in localStorage that mirrors the API's rules and error shapes; demo `demo@village.test` / `Demo!pass1`). Page tests can `vi.spyOn(authApi, …)`. `src/api/types.ts` mirrors the API contracts and its problem+json errors as `ApiError` (`title` = machine code like `invalid_credentials`).
  - `auth/`: `AuthProvider` loads the user via `getMe()` on startup (`user` is `undefined` while loading, `null` when signed out). `RequireAuth` guards `/home` and `/profile-setup` (`/reset-password` and `/verify-email` are open, since their links come from emails) (signed out → `/login` with `state.from`; profile incomplete → `/profile-setup`); `RedirectIfSignedIn` guards the signed-out pages and returns users to `state.from` (default `/home`).
  - Forms use `lib/useForm` (errors show after blur or submit; failed submit focuses the first invalid field; validators return `undefined` for valid fields), `lib/validators` + `lib/rules` (same rules as the API), and `lib/errors` (`friendlyError`, `fieldErrorsFrom` map API errors to plain-language messages).
  - Routes: `/` is the public landing page (`WideLayout`; signed-in visitors go to `/home`); every other page uses `Layout` (one centered card). Both share `SiteHeader`. Landing text lives in `pages/landingContent.ts`; the headline rotates every `SLIDE_MS` unless `prefers-reduced-motion`, and screen readers get one static `h1`.
  - `src/theme.css` is the only place colors, fonts (Cormorant Garamond headings via `@fontsource`, imported there), sizes, spacing, radii and motion timings are defined (CSS variables); everything else, including `index.css`, must use `var(--…)` so the design system can replace that one file. Look: light gray, white and black.
  - Tests: `src/test/renderApp.tsx` renders the whole app at a path with the stub (no delay under `MODE === 'test'`); `src/test/setup.ts` clears localStorage before each test.
- Config: one root `.env.example`. API settings use ASP.NET's `Section__Key` env var form (e.g. `ConnectionStrings__Default`, `Jwt__SigningKey`). Only `VITE_*` vars reach the browser; Vite reads them from the repo-root `.env` (`envDir: '..'` in `web/vite.config.ts`), and `main.tsx` shows a config error if `VITE_API_BASE_URL` is missing. .NET doesn't read `.env` files: the API uses appsettings plus real environment variables.
- Planned infra (Sprint 0 in `mvp.md`, not built yet): Azure, Terraform, API gateway, GitHub CI/CD.
