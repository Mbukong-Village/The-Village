# The Village App

Will host the source code for everything the Village.

Monorepo for The Village App. Built so far: Sprint 1 (sign-up, login and user management), Sprint 2 (family profiles, the journey engine and monthly groups), most of Sprint 3 (communities: browse, search, join and leave; the Admin tools are still to come) and part of Sprint 4 (posting: the feed and posts work end to end, review before publishing and the audit log are in the API, and comments, likes, house rules, report and block are built in the web app but still need their API endpoints) and the start of Sprint 5 (video upload: creators upload straight to the video service, Cloudflare Stream, and videos wait for review; the API is built and the web app has the upload screen). See `SPEC.md` for what we're building, `DECISIONS.md` for why it's built this way, and `mvp.md` for the sprint plan.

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
(cd api && dotnet ef database update --project Api)   # creates the tables, the 5 roles and the journey stages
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

**Demo data: an Admin, creators and fake videos** (once per database)

```sh
cd api && dotnet run --project Api -- seed-demo
```

Then sign in as **admin@village.test** / **Demo!pass1** (development only; it's on the Admin list in `appsettings.Development.json`). `/home` is the video feed: 20 published videos from three made-up creators across four Topic communities, plus 8 videos labelled "(AI demo)" in **Month 6** (the Admin's family gets a demo child born six months ago, so the Admin is in Month 6). They all play one public test stream (`Video:FakeSampleStreamUrl`), since the fake video provider stores no files. Running `seed-demo` again only adds what's missing.

On the feed: swipe, scroll or use the arrow keys; Like, Comments, Share and the **⋯** menu (Report, Block, Not interested) are on each video. After 20 minutes of watching, it pauses and suggests a break; turn that off in **Settings**. **Share** copies a link to the video's own page (`/videos/{id}`), with its comments below; someone who isn't in that community is asked to join it first.

**Sign up and log in**

1. Click **Create an account**. Use a password with 8+ characters, an uppercase letter, a lowercase letter, a number and a symbol.
2. You're logged in straight away (email verification is off by default, see section 6). Fill in **Set up your profile**, and you'll land on your **Family Dashboard**.
3. There's no real email yet. Forgot password writes its link to **terminal 1** as `[DEV EMAIL] Password reset …`; open it in the browser. With verification on, the verify link appears the same way as `[DEV EMAIL] Verify email for …`.

**Try the family features** (Parent accounts)

1. On the dashboard, click **Add your first child**. Enter a nickname and the birth month and year, or switch on **Expecting a baby** and enter the due month and year.
2. Back on the dashboard, each child has a card with their age, age range, journey stage, a short summary and one milestone (text in `api/Api/Data/JourneySeed.cs`, a first draft for the content team to check).
3. **Your groups** shows the monthly groups you're in, such as "Month 7", and any move in the last 30 days. Click a group to open its community page.
4. Click **Edit** on a card to change or remove a child.

**Try communities** (Parents, and approved Mentors and Specialists)

1. Click **Communities** in the top bar. **My communities** lists the ones you're in, Monthly first.
2. **Discover** lists every community, with search, type and age filters, and "Suggested for you" (Topic communities for your children's ages). Every month is listed, but only your child's own month can be joined.
3. Click a community's name for its page: Join or Leave (Leave asks first), and its posts (see **Try posting** below). Leaving a Monthly community means the app won't add you back; you can rejoin while your child is that age.
4. The eight Topic communities' descriptions are in `api/Api/Data/CommunitySeed.cs`; their starter posts (`seed-starter-posts`) in `api/Api/Posting/StarterPosts.cs`.

**Try posting** (members of a community)

The feed and posts work against the API, but two things stand in the way of a new account for now:
- **Email verification is off,** so new accounts count as unverified and can't post.
- **The house-rules endpoints aren't built,** so the composer can't ask you to agree.

Until both are fixed (SPEC.md Sprint 4, Q1 and the endpoint table), mark your account ready by hand:

```sh
docker exec -it village-db psql -U village -d village -c "
  UPDATE users SET email_confirmed = true, email_verified_at = now() WHERE email = 'you@example.com';
  INSERT INTO house_rules_acceptances (user_id, version, accepted_at)
    SELECT id, 1, now() FROM users WHERE email = 'you@example.com' ON CONFLICT DO NOTHING;"
```

Then log in again, open a community you've joined, and write a post (up to 2,000 characters; plain text only).

- **New posts go up at once.** Every Parent can post and comment in the groups they're in (no email check unless `Auth:RequireEmailVerification` is on). Screening still refuses blocked words and holds flagged posts for a Moderator. To make every post wait for a Moderator, start the API with `Posting__ReviewAllPosts=true` (see section 6).
- **Personal details:** a phone number, email address or street address in a post asks "Share personal details?" first. Some words are refused, and some hold a post for review even with review off: the lists are `Screening:BlockedTerms` and `FlaggedTerms` in `appsettings.json`.
- **Limit:** 5 posts an hour per person.
- **Still to come:** the comment count on each card opens the post's page. Comments, likes, Report, Block and the house-rules dialog appear on these pages but **fail against the real API** until their endpoints are built; they work in the web tests, which use the in-browser stand-in. Share works.

**Review posts as a Moderator.** There's no review screen yet; use the API.
1. As an Admin (below), find the person's id with `GET /api/v1/users`.
2. Make them a Moderator with `PUT /api/v1/users/{id}/roles` and the body `["Moderator"]`. This replaces their other roles except Admin, so include `"Parent"` if they should keep it.
3. Log in as the Moderator (or as an Admin, who can review too), list the waiting posts, and approve or reject one, sending back the `submittedAt` the list gave:

```sh
curl -c /tmp/mod.txt -H 'Content-Type: application/json' -d '{"email":"mod@example.com","password":"…"}' 'http://localhost:5190/api/v1/auth/login?useCookies=true'
curl -b /tmp/mod.txt http://localhost:5190/api/v1/moderation/posts
curl -b /tmp/mod.txt -H 'Content-Type: application/json' -d '{"submittedAt":"<from the list>"}' http://localhost:5190/api/v1/moderation/posts/<postId>/approve
curl -b /tmp/mod.txt -H 'Content-Type: application/json' -d '{"submittedAt":"<from the list>","reason":"Off topic"}' http://localhost:5190/api/v1/moderation/posts/<postId>/reject
```

Moderators can't review their own posts. If the writer edited the post since the list was loaded, the decision is refused (`ChangedDuringReview`): list again and review the new version.

**Upload a video.** Open **Upload video** in the header (http://localhost:5173/videos/upload). It's there for every member (Parents included); every video waits for a Moderator or Admin before others see it. Uploading also needs what posting needs (a verified email and the house rules accepted: see **Try posting**). Pick the community it's for (only ones you've joined; a community's page has **Upload a video** with it chosen). Locally the API uses its stand-in video service (`Video:Provider=Fake`): the browser uploads to the API's own tus stand-in (`/api/v1/dev/tusupload`, set by `Video:FakeUploadUrl` in `appsettings.Development.json`), which throws the file away, and "processing" finishes on its own about 3 seconds later. The thumbnail doesn't load locally. Every video then waits for review. There's no review screen for videos yet; as a Moderator or Admin:

```sh
curl -b /tmp/mod.txt http://localhost:5190/api/v1/moderation/videos
curl -b /tmp/mod.txt -H 'Content-Type: application/json' -d '{"submittedAt":"<from the list>"}' http://localhost:5190/api/v1/moderation/videos/<videoId>/approve
```

To use real Cloudflare Stream instead, set `Video__Provider=Cloudflare` and the six `Video__Cloudflare__*` values (section 6). Cloudflare can't call `localhost`, so the processing callback needs a public address (a tunnel) when testing this way.

**Audit log.** Role changes, manual reconcile runs, post approvals and rejections, and video processing, approvals, rejections and deletions are recorded in the `audit_log` table, with who, what, to what and when, and no personal details. There's no screen for it yet:

```sh
docker exec -it village-db psql -U village -d village -c "SELECT created_at, action, target_type, target_id, details FROM audit_log ORDER BY created_at DESC LIMIT 20;"
```

After pulling new code, run `cd api && dotnet ef database update --project Api` again if there are new migrations.

**Make yourself Admin** (unlocks `GET /api/v1/users` and `PUT /api/v1/users/{id}/roles`): sign up, then stop the API (Ctrl+C) and start it with your email:

```sh
cd api && Admin__Emails__0=you@example.com dotnet run --project Api
```

Emails on the Admin list must verify even with verification off: open the `[DEV EMAIL] Verify email for …` link from terminal 1, then log in. Start the API this way every time: it syncs Admins to this list when it starts, so starting without the variable removes your Admin role.

**Monthly groups and the daily job.** The API moves parents between monthly groups by itself: every day at 02:00 UTC, and once at startup if the last run was more than a day ago. To run it now as an Admin (it returns counts only):

```sh
curl -c /tmp/admin.txt -H 'Content-Type: application/json' -d '{"email":"you@example.com","password":"…"}' 'http://localhost:5190/api/v1/auth/login?useCookies=true'
curl -b /tmp/admin.txt -X POST http://localhost:5190/api/v1/admin/cohorts/reconcile
```

## 4. Run the tests

**API tests** (478 at the last run). These need the Docker engine running (`colima start`). Each run starts its own throwaway Postgres, so your local data is never touched. Most tests run with `Posting:ReviewAllPosts` off so posts publish at once; `PostReviewTests` turns it on.

```sh
cd api
dotnet test Api.slnx                                                   # all
dotnet test Api.slnx --filter "FullyQualifiedName~AuthorizationTests"  # one class
dotnet test Api.slnx --filter "FullyQualifiedName~Parent_WithCookie_CannotListUsers"  # one test
dotnet test Api.slnx --filter "FullyQualifiedName~CohortPlannerTests|FullyQualifiedName~AgeCalculationEngineTests|FullyQualifiedName~PostingRulesTests|FullyQualifiedName~ContentScreeningTests|FullyQualifiedName~VideoRulesTests|FullyQualifiedName~LocalVideoProviderTests|FullyQualifiedName~CloudflareStreamProviderTests"  # unit tests only (no Docker needed)
```

**Web tests** (306 at the last run). These don't need the API: they use an in-browser stand-in for it, which follows the API's rules. For posting it also covers the endpoints the API doesn't have yet (`web/src/api/stubPostApi.ts`). No test ever calls the video service (Bunny Stream): the API tests use the local video stand-in or a fake HTTP connection, and the web tests use `stubVideoApi.ts`.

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
| Email verification (`Auth:RequireEmailVerification`, default `false` in `appsettings.json`: new accounts are active at once; `true` sends a verify link first). Admin-list emails always verify. | `api/Api/appsettings.json`; override with `Auth__RequireEmailVerification=true`. |
| Join and leave limit (`RateLimits:MembershipChangesPerMinute` = 30, per user) | `api/Api/appsettings.json`; override with `RateLimits__MembershipChangesPerMinute=…`. |
| Posting limits, per user per hour: `RateLimits:PostsPerHour` = 5, `CommentsPerHour` = 30, `LikesPerHour` = 120 (the likes limit takes effect once the like endpoints exist) | `api/Api/appsettings.json`; override with `RateLimits__PostsPerHour=…` etc. |
| Review before publishing (`Posting:ReviewAllPosts`, default `false`; when `true` every new or edited post waits for a Moderator; comments never do) | `api/Api/appsettings.json`; override with `Posting__ReviewAllPosts=true`. |
| Deleted posts and comments (`Posting:RetentionDays` = 30, then removed unless reported; `Posting:PurgeScheduleEnabled`, `Posting:PurgeRunAtUtc` = 03:00) | `api/Api/appsettings.json`; override with `Posting__RetentionDays=…` etc. |
| Screening word lists (`Screening:BlockedTerms` are refused; `Screening:FlaggedTerms` hold a post or comment for review). A stand-in until a real content-safety service replaces it. | `api/Api/appsettings.json`; override with `Screening__BlockedTerms__0=…` etc. |
| Videos (`Video:Provider`: `Fake` in-memory stand-in, or `Bunny`; `Video:MaxSizeBytes` = 1 GB, `MaxDurationSeconds` = 360, `UploadLinkMinutes` = 120, `PlaybackMinutes` = 60, `FeedPoolSize` = 500; `RateLimits:VideoUploadsPerDay` = 5; `Video:FakeSampleStreamUrl`, development only, the stream every fake video plays) | `api/Api/appsettings.json`; override with `Video__Provider=…` etc. |
| Bunny Stream (`Video:Bunny:LibraryId`, `ApiKey`, `TokenKey`, `WebhookKey`, `CdnHostname`). All are required with `Video:Provider=Bunny`. | Environment variables only for the keys (`Video__Bunny__ApiKey=…`), never appsettings. |
| Sign-in length (`Auth:LongSessionDays` = 21: Parents and Specialists, unless they're also Admin or Moderator, stay signed in for 21 days from signing in, on the web and on phones; everyone else `CookieDays` / `RefreshTokenDays` = 14, renewed while in use) | `api/Api/appsettings.json`; override with `Auth__LongSessionDays=…`. |
| Container and Azure (`Database:MigrateOnStartup`, `Demo:*`) | See `deploy/azure/README.md`. |
| Monthly groups (`Cohorts:HighestMonth` = 35, the last "Month N" group; `Cohorts:ScheduleEnabled`, `Cohorts:RunAtUtc` = 02:00, `Cohorts:BatchSize`) | `api/Api/appsettings.json`; override with `Cohorts__HighestMonth=…` etc. Turn the schedule off when another host (e.g. an Azure Functions timer) runs the job. |
| Web app's API address | `VITE_API_BASE_URL` in the repo-root `.env` (for `npm run dev`). Empty means the API is on the same site, as in the published app and the container. |
| Local database password | `POSTGRES_PASSWORD` in `.env` (default `village_dev`, local only). |

## 7. Deploy to Azure

One container image (the `Dockerfile` at the repo root: the API serving the built web app) runs on Azure App Service with PostgreSQL Flexible Server and Key Vault:

```sh
brew install azure-cli && az login
ADMIN_EMAIL=you@example.com deploy/azure/deploy.sh
```

What it creates, what it costs, and what isn't set up yet (real video uploads, email): `deploy/azure/README.md`. To try the image locally: `docker build -t village .`, then run it with `ConnectionStrings__Default` pointing at a database.

## 8. Troubleshooting

| Problem | Fix |
|---------|-----|
| `dotnet: command not found` | Open a new terminal, or run `export PATH="/usr/local/share/dotnet:$PATH"`. |
| `Cannot connect to the Docker daemon` | Run `colima start`. |
| API exits at startup with a database connection error | Run `docker compose up -d --wait`. The API needs the database to start. |
| Port 5432 is already in use | Another Postgres is running. Stop it, or change the port mapping in `docker-compose.yml` and the connection string in `appsettings.Development.json`. |
| Can't stay logged in on Safari | Locally the API sends a Secure cookie over plain http; Chrome and Firefox accept that, but Safari may not. Use Chrome or Firefox for local development. |
| The page says "We can't reach The Village" | The API isn't running or can't be reached. Start it (section 3) and click **Try again**. |
| `429 Too Many Requests` while testing by hand | The rate limits are per IP (login 10/minute, register 5/hour), and join or leave is 30/minute per user. Wait, or restart the API to reset them. |
| "You've posted a lot in the last hour" | Posts (5/hour) and comments (30/hour) are counted from the database, so restarting doesn't reset them. Wait, or raise `RateLimits__PostsPerHour`. |
| "Verify your email address to post" | Email verification is off, so new accounts are unverified. Mark yours verified with the SQL under **Try posting** (section 3). |
| "We couldn't load the house rules" | The house-rules endpoints aren't built yet. Accept them with the SQL under **Try posting** (section 3). |
| Other people can't see my post | It's waiting for review ("Awaiting review"): screening flagged it, or `Posting:ReviewAllPosts` is on. A Moderator approves it (section 3). |
| No **Upload video** link | Your account has no community role yet (a Mentor or Specialist waiting for approval). An Admin gives the role with `PUT /api/v1/users/{id}/roles`. |
| "Read and accept the house rules before uploading" or "Verify your email address to upload videos" | Uploading needs what posting needs: use the SQL under **Try posting** (section 3). |
| A video stays on "Processing" | With the local stand-in it finishes about 3 seconds after the upload, unless the API restarted in between (start a new upload). With Cloudflare, check the webhook address is public and `Video__Cloudflare__WebhookSecret` matches. |
| API won't start: "Video:Provider is Cloudflare but these settings are missing" | Set the named `Video__Cloudflare__*` variables, or use `Video__Provider=Local`. |
| Comments, likes, Report or Block fail with an error | Their API endpoints aren't built yet (SPEC.md Sprint 4). They work in the web tests only. |
