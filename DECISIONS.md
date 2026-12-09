# Decisions

The main technical choices so far, why we made them, and what they cost us. Product decisions (roles, children, age limits) are listed in `SPEC.md` under "Decisions".

## 1. PostgreSQL, not SQLite

**Choice:** PostgreSQL everywhere: Azure Database for PostgreSQL in production, Postgres 18 in Docker locally, and a throwaway Postgres container in the API tests.

**Why:** SQLite was suggested because it needs no setup. We chose PostgreSQL so that local runs and tests use the same engine as production. SQLite behaves differently in ways that matter here:
- it allows only one writer at a time;
- it can't alter tables in place, so EF Core migrations rebuild them;
- its type and text-comparison rules are different (for example, time zones and case sensitivity).

Bugs caused by those differences would only show up in Azure.

**Cost:** developers need a Docker engine (we use Colima) to run the API and its tests. SQLite would still be fine for a throwaway prototype or an offline demo.

## 2. ASP.NET Core Identity with its built-in tokens

**Choice:** ASP.NET Core Identity stores users in our own database and handles:
- password hashing and the password rules;
- lockout;
- email-verification and password-reset tokens;
- sessions.

**Options we rejected:**
- **Our own JWTs** (the first plan): more security-sensitive code for us to write, test and maintain.
- **Azure Entra External ID:** Microsoft would host sign-up and login, but our rules (date of birth, under-10 children, role requests) would live partly outside the app, and the screens would be harder to control.

**Cost:**
- **The bearer tokens are opaque, not JWTs.** They're protected with ASP.NET Data Protection, so:
  - production needs one **shared, persisted key ring** (for example in Azure Blob Storage or Key Vault), or tokens stop working after restarts or across instances;
  - other services can't check the tokens on their own.
- **A single device can't be logged out on its own.** Mobile logout ends every session for that user, and an access token that's already been issued keeps working for up to 15 minutes. The unused `refresh_tokens` table is kept for the day we need per-device logout.

## 3. A cookie for the web app, bearer tokens for mobile

**Choice:**
- **Web:** Identity's session cookie: **HttpOnly** (page scripts can't read it, so an injected script can't steal it), **Secure** (sent only over HTTPS), **SameSite=Lax**, and valid for 14 days, renewed while in use. The React app never handles tokens.
- **Mobile (later):** bearer tokens: a 15-minute access token and a 14-day refresh token.
- Every endpoint accepts either.

**Why:**
- Cookies are the safest default for browsers. SameSite=Lax blocks cookie-carrying requests from other sites, and CORS lets only the configured web address call the API with credentials.
- Mobile apps have no browser cookie store, so they need tokens.

**Cost:**
- **The web app and the API must share a site** in production (for example `app.example.org` and `api.example.org`), or the cookie needs `SameSite=None`. That has to be planned in the Azure domain setup.
- **Locally, the cookie is Secure while the apps run on plain `http://localhost`.** Chrome and Firefox allow that, but Safari may not.

## 4. Admins are chosen through configuration only

**Choice:** the app never grants or removes Admin. The owners list Admin emails in `Admin:Emails` (Azure app settings in production). The API syncs the Admin role to that list when it starts, and when a listed user verifies their email.

**Why:** only the app owners and team should control who is Admin, and a compromised Admin account shouldn't be able to create more Admins.

**Cost:** the API needs the database when it starts, and changing the Admin list means restarting the API.

## 5. New accounts don't verify their email (for now)

**Choice:** `Auth:RequireEmailVerification` is `false`, so sign-up makes an active account and the web app logs the new user in. The verify-email flow is still there and comes back with `true`. Emails on the `Admin:Emails` list must always verify before they get Admin.

**Why:** there's no real email service yet (links only go to the API log), and people trying the app couldn't get past sign-up.

**Cost:** anyone can sign up with an address they don't own. Turn verification back on once Azure Communication Services sends real email.

## 6. Testing approach

- **API:** integration tests run the real app against a real Postgres started by Testcontainers. They're slower than in-memory tests, but they exercise real SQL, migrations, cookies and authorization.
- **Web:** page tests run the real routes and forms against an in-browser stub of the API. The API client itself is tested separately with a fake `fetch`.
