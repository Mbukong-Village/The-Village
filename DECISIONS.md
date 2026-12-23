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

## 7. Cloudflare Stream for video

**Choice:** Cloudflare Stream stores, encodes and streams videos, and makes their thumbnails. Browsers upload straight to Cloudflare with a one-time upload address. Cloudflare tells the API by a signed callback when a video is ready. All of this sits behind `IVideoProvider`, so the rest of the app doesn't depend on Cloudflare.

**Options we rejected:**
- **Mux:** much the same features: direct uploads, signed webhooks, thumbnails.
- **Azure Blob Storage with our own processing:** the browser would upload to a SAS address and Event Grid would tell the API. But we'd have to transcode, make thumbnails and serve adaptive streams ourselves (an ffmpeg job), which is much more to build and run. Azure Media Services, the managed Azure option, was retired in 2024.

**Cost:**
- **Video files live outside Azure,** with another company processing them. That needs checking against the privacy policy (SPEC.md, Sprint 5, Q7).
- **Billing is per minute** stored and per minute watched.
- **The "Blob Storage Integration" line in `mvp.md`** isn't used for videos.
- **Uploads over 200 MB** would need Cloudflare's resumable (tus) uploads. Videos are capped at 200 MB for now.
- **Callbacks only reach a public address,** so development uses `LocalVideoProvider`. Testing against real Cloudflare needs a tunnel.

## 8. The API serves the web app

**Choice (December 2026):** in production the API serves the built React app from `wwwroot`. `dotnet publish` runs `npm ci` and `npm run build` in `web/` and copies `dist/` there (`Api.csproj`, target `PublishWebApp`; skip with `-p:SkipWebApp=true`). `Web/WebAppHosting.cs`:
- serves the files; Vite's hashed `/assets/…` files are cached for a year, everything else (above all `index.html`) is revalidated on every load;
- answers client routes (`/communities/123`, any GET or HEAD path without a file extension) with `index.html`;
- keeps `/api/…` and `/health` for the API: an unknown API path is a JSON 404, never the HTML page.

The web app calls `/api` on its own site (`VITE_API_BASE_URL` is now optional and empty by default). In development the Vite dev server forwards `/api` and `/health` to the API on `localhost:5190`, so development works the same way. The publish build always clears `VITE_API_BASE_URL`, so a developer's `.env` can't send the live site to localhost.

**Why:**
- **One place sets the security headers** (CSP, HSTS and the rest) for the pages and the API (docs/threat-model.md X2).
- **One site:** the auth cookie is first-party, and production needs no CORS (`Cors:AllowedOrigins` stays empty).
- **One thing to deploy** while the app is small.

**Options we rejected:**
- **Azure Static Web Apps** with a `staticwebapp.config.json`: the headers would live in two places.
- **A `<meta>` Content Security Policy only:** it can't set `frame-ancestors`, and HSTS can't be set from a page.

**Cost:**
- Every release of the web app is a release of the API.
- The API serves static files too. A CDN in front (Sprint 0) can cache `/assets` if that ever matters.
- Publishing needs Node and npm on the build machine.

## 9. One shared API client; the phone app is Expo

**Choice (December 2026):** the API types, the HTTP client, the `*Api` interfaces, the shared rules and the stubs move into `packages/client` (`@village/client`), an npm workspace used by both `web/` and the new `mobile/` app. The phone app is **React Native with Expo** (Expo Router), run in Expo Go during development. The web app signs in with the session cookie and the phone with bearer tokens (see 3), so the client takes the sign-in method as a setting. On the phone, entering Kids Zone swaps the parent's tokens for Kids Zone tokens, which the API gate limits just as it limits the web's Kids Zone cookie (SPEC.md "Mobile app").

**Why:**
- **One copy of the contract:** a field renamed in the API is renamed once, and both apps' type checks catch it.
- **The stubs and rules already exist** and are tested; the phone app reuses them instead of a second copy.
- **Expo** lets the app run on a real phone without Xcode or Android Studio, and `mvp.md` already staffs a React Native developer.
- **Kids Zone tokens, not a flag in the app:** if the app kept the parent's tokens and only hid screens, anyone past the app could reach the whole account. Without the parent's tokens on the phone, the server refuses.

**Options we rejected:**
- **Copying `web/src/api` into the app:** two copies drift.
- **Generating a client from OpenAPI:** the API has no OpenAPI document yet, and the hand-written stubs would still be needed for tests.
- **A web view of the web app:** no secure token storage, poor video and gestures, and no real Kids Zone lock.

**Cost:**
- The repo becomes an npm workspace: `npm install` runs at the root, and the web build depends on the package.
- The client package must stay free of browser and React Native imports.
- The API's refresh endpoint must carry the Kids Zone mark over to new tokens.

## 10. Push notifications: fixed sentences, sent directly to Apple, Google and browsers

**Choice (December 2026):** every in-app notification can also go out as a push notification to the person's phones (APNs for iOS, Firebase Cloud Messaging for Android) and browsers (Web Push with VAPID), sent by the API itself, with no push service in between. The text is one fixed sentence per kind (`PushText.For(kind)`, which takes nothing but the kind), so no name, nickname, title or written text can reach a lock screen. A background dispatcher sends from the `notifications` table as an outbox, with retries, expiry and removal of dead devices (SPEC.md "Push notifications").

**Why:**
- **Nothing private leaves the app:** a sentence that can't take arguments can't leak a child's name, however a future kind is added. Apple, Google and browser vendors see only that sentence and ids.
- **No middleman:** the only outside parties are the platforms that must deliver the message anyway. The keys stay in environment variables, like every other provider secret.
- **Web too:** parents who mostly use the web app get the same notices.
- **The outbox** means a notification is never sent for something that was rolled back, and a slow or failed send never slows the request that created it.

**Options we rejected:**
- **Expo Push Service:** one integration instead of two, but it adds a third party that sees every device token and message.
- **A third-party notification service** (OneSignal and similar): another processor of personal data and another account to run.
- **Templates with names** ("Ada's group moved to Month 5"): friendlier, but one mistake shows a child's name on a lock screen.

**Cost:**
- Three senders to build and keep working (APNs JWT, FCM OAuth, Web Push encryption).
- Trying push on a real phone needs a development build, an Apple Developer account and a Firebase project; Expo Go can't receive these notifications.
- Notifications are less specific; the details are one tap away, after sign-in.
