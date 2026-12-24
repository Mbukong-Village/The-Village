# Threat model

**Scope:** login, family data, uploads and the AI Family Assistant.
**Date:** 23 December 2026. Reviewed against commit `28e0f59` plus the uncommitted work on `development-branch` (Sprints 5–12 in progress).
**Method:** for each area, the assets, who might attack them, the entry points, and threats by STRIDE category (Spoofing, Tampering, Repudiation, Information disclosure, Denial of service, Elevation of privilege), each with the defence already in place. Findings come from reading the code; each cites `file:line`. The AI assistant isn't built yet, so it is modelled from its design in `SPEC.md` (Sprint 11).

**Severity:**
- **High:** realistically lets someone take over an account, read or change another person's or family's data, get round content review, or exposes secrets. Fixed before launch.
- **Medium:** needs unlikely conditions, or the impact is limited. Fixed or planned, with a recorded decision.
- **Low:** hardening.

Review this document whenever one of these areas changes, and before launch.

## The system and its trust boundaries

```
Browser (React app) ──HTTPS, cookie──▶ API (ASP.NET Core) ──▶ PostgreSQL
Mobile (later)      ──HTTPS, bearer──▶     │
                                           ├──▶ Bunny Stream (video API; signed tus uploads; signed CDN links)
Browser ──tus upload, no cookies──▶ Bunny  │◀── Bunny webhook (signed)
                                           ├──▶ Azure Communication Services (calls; email later)
                                           ├──▶ Azure OpenAI and Azure AI Content Safety (assistant, not built)
                                           └──▶ Email (today: written to the log)
```

- **Untrusted:** everything from the browser or mobile app, the Bunny webhook until its signature is checked, and any AI output until it's checked.
- **Trusted:** the API, the database, and config from environment variables. Provider secrets come only from environment variables (CLAUDE.md).
- **People:** Parents, Mentors, Specialists, Creators, Moderators and Admins. Admin is granted only from config (`Admin:Emails`), never through the API.

## Findings

| ID | Area | Finding | Severity | Status |
|----|------|---------|----------|--------|
| X1 | Cross-cutting | The development email sender runs in every environment and logs live verify and reset links | **High** | Fix in this request |
| U1 | Uploads | The uploader can keep getting playback links for their own Rejected or Removed video | **High** | Fix in this request |
| U2 | Uploads | An upload link stays valid for 2 hours and may let the uploader replace an approved file without review | **High** (unconfirmed with Bunny) | Fix in this request |
| D1 | Dependencies | ASP.NET Core 11.0.0 has a high-severity denial-of-service flaw (CVE-2026-133289, GHSA-fq9x-gv3c-8fxr) and a moderate one (CVE-2026-136581, GHSA-47j5-f64q-w7xc) | **High** | Fix in this request: packages and runtime to 11.0.1 |
| X2 | Cross-cutting | No CSP, HSTS or other security headers | Medium | Fix in this request (step 4) |
| X3 | Cross-cutting | No dependency or secret scanning in CI | Medium | Fix in this request (step 2) |
| X4 | Cross-cutting | Fake providers (video, calls) are the default and allowed in production | Medium | Fix with X1 (same startup check) |
| X5 | Cross-cutting | Data Protection keys aren't persisted or shared | Medium | Planned: Sprint 0 (key ring in Blob Storage or Key Vault) |
| X6 | Cross-cutting | Rate limits use the connecting IP; behind the gateway every user shares one | Medium | Planned: Sprint 0 (forwarded headers with known proxies) |
| L1 | Login | Five wrong passwords lock anyone's account for 15 minutes, repeatably | Medium | Decision needed (Q1) |
| L2 | Login | Login and register reveal which emails have accounts | Medium | Decision needed (Q2) |
| L3 | Login | Someone can register an Admin's email first; there's no way to resend verification | Medium | Planned: resend-verification endpoint (already in SPEC, not built) |
| L4 | Login | Refresh tokens aren't rotated and `/auth/refresh` has no rate limit | Low | Accepted for now (DECISIONS.md 2) |
| L5 | Login | Web logout doesn't end a copied cookie | Low | Accepted for now (DECISIONS.md 2) |
| L6 | Login | Suspended accounts can still sign in | Low | Planned: Sprint 12 moderator console (suspension) |
| U3 | Uploads | Watching a published video doesn't check community membership | Medium | Planned: video viewing plan, step 4 |
| U4 | Uploads | The web upload doesn't speak Bunny's tus protocol (uploads would fail) | Medium (functional) | Planned: before Bunny goes live |
| U5 | Uploads | Thumbnail links are valid for the whole video folder for 1 hour | Low | Planned with U1 |
| U6 | Uploads | Video reads that call Bunny have no rate limit | Low | Planned with U1 |
| F1 | Family | No account or family deletion; age history survives removing a child | Medium | Planned: personal-data framework (Sprint 11, step 13) |
| F2 | Family | Child add, edit and delete have no rate limit; editing a birth month walks through Monthly groups | Medium | Planned: rate limit with the Sprint 12 fixes |
| F3 | Family | The Kids Zone PIN lock never gets longer | Low | Planned: Kids Zone step 5 |
| F4 | Family | Setting the PIN checks the account password without Identity's lockout | Low | Planned: Kids Zone step 5 |
| F5 | Family | Nicknames accept control and invisible characters | Low | Planned |
| F6 | Family | Two web API layers (`settingsApi`, `videoFeedApi`) always use their in-browser stubs | Medium | Planned: swipe feed step 5 must switch them like the others |
| A1 | Assistant | What Azure keeps of questions sent to it (abuse monitoring) | Medium | Decision needed (Sprint 11 Q7, Q9) |
| A2 | Assistant | A removed child's conversations keep their text (only the child link is cleared) | Low | Accepted: the text is the parent's own; 30-day deletion applies |
| A3 | Assistant | The CI live eval holds Azure keys | Low | Design rule: `pull_request` only, never `pull_request_target`; skipped for forks |

The **High** findings are fixed one at a time in step 5 of this request, each with a test. Medium findings marked "Fix in this request" are steps 2–4. The others are planned in the step or sprint named.

---

## 1. Login

**Assets:** accounts and sessions (the web cookie; bearer and refresh tokens for mobile), passwords, verify and reset links, roles (Admin above all).
**Attackers:** someone online guessing passwords or listing emails; someone with a stolen cookie or token; someone trying to make themselves Admin.
**Entry points:** `/auth/register`, `/auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/forgot-password`, `/auth/reset-password`, `/auth/verify-email`, `/users/me`, `/users/{id}/roles`.

| STRIDE | Threat | Defence in place |
|---|---|---|
| S | Password guessing | Password rules: 8+ characters with upper, lower, digit and symbol (`Auth/AuthSetup.cs:24-28`); lockout after 5 failures (`:30-32`); 10 logins per minute per IP (`:82`) |
| S | Stolen cookie | HttpOnly, Secure, SameSite=Lax (`AuthSetup.cs:44-47`); the security stamp is rechecked every minute, so a password reset ends sessions (`:62`) |
| S | Cross-site request forgery | SameSite=Lax, JSON-only bodies, no GET that changes anything |
| T | Changing your own role | Sign-up can only pick Parent, Mentor or Specialist (`Data/Entities/Role.cs:17`); `PUT /users/{id}/roles` is Admin-only and never grants Admin (`Endpoints/AdminUserEndpoints.cs:21,69-71`); Admin comes only from config and a verified email (`Auth/AdminRoster.cs:31`) |
| R | Denying an Admin action | Role changes and moderation actions are audited (`Audit/AuditLog.cs`) |
| I | Listing emails | Forgot-password answers the same either way (`Endpoints/AuthEndpoints.cs:184`); **login and register don't (L2)** |
| I | Reset links leaking | Single use (bound to the security stamp), 1-day expiry; **but logged in every environment (X1)** |
| D | Locking people out | **Lockout can be triggered by anyone (L1)** |
| E | Becoming Admin | Admin-listed emails must verify; only verified emails get Admin (`AuthEndpoints.cs:41`) |

**X1 (High). The development email sender runs in production and logs live links.** `Auth/AuthSetup.cs:40` registers `LogEmailSender` in every environment, and `Auth/LogEmailSender.cs:12,18` writes the address and the full verify or reset link (with its token) to the log as a warning. Anyone who can read production logs (operators, a log service, a leaked log export) can reset any account's password. It also puts email addresses in the logs. **Fix:** use it only in Development and tests, and refuse to start anywhere else until a real email sender is configured. The same startup check refuses the Fake video and call providers outside Development (X4).

**L1 (Medium). Anyone can keep someone else locked out.** Five wrong passwords lock the account for 15 minutes (`AuthSetup.cs:30-32`, `AuthEndpoints.cs:117`), and one IP may try 10 a minute. Knowing someone's email is enough to keep them out. **Options:** count failures per email and per IP and slow down rather than lock, or add a challenge after repeated failures (Q1).

**L2 (Medium). Emails can be listed.** Login answers `email_not_verified` or `locked_out` for a real account even with a wrong password (`AuthEndpoints.cs:119-121`). Register returns Identity's `DuplicateEmail` (`:68`). An unknown email answers faster, because no password is hashed. **Options:** answer `invalid_credentials` unless the password was right; give register a neutral "check your email" answer; hash a dummy password for unknown emails (Q2).

**L3 (Medium). Squatting an email, including an Admin's.** With verification off (`appsettings.json:21`), anyone can register any address and it's active at once. An Admin-listed address goes Pending and needs its link, but the link is sent once and there is no resend endpoint, although the web app calls `/auth/resend-verification` (`web/src/api/apiClient.ts:52`). Someone who registers the Admin's address first blocks the real Admin until the database is edited. **Fix:** build resend-verification (rate-limited), and have a successful password reset confirm the email.

## 2. Family data

**Assets:** children's nicknames and birth month and year (and from those, their age); which Monthly groups a parent is in; the Kids Zone PIN and watch history.
**Attackers:** another member trying to see someone's children; a child on the parent's device (Kids Zone); someone with database or log access.
**Entry points:** `/family/children…`, `/family/dashboard`, `/family/groups`, `/communities…`, `/kids-zone/…`.

| STRIDE | Threat | Defence in place |
|---|---|---|
| S | Using another family's child | Every child query filters by the caller's family; others are `404` (`Endpoints/FamilyEndpoints.cs:133-137`) |
| T | Setting fields you shouldn't | Requests carry only nickname, year and month, copied by hand (`Endpoints/Contracts.cs:25`, `FamilyEndpoints.cs:80-89,108-111`) |
| R | — | Child changes write membership events (`Cohorts/CohortService.cs:75-81`) |
| I | Seeing who's in a Monthly group | Communities show a count and your own status, never members (`Communities/CommunityService.cs:13-15,240-256`); non-parents can't see Monthly communities (`:80-82`) |
| I | Nicknames in logs or audit | Never logged; audit holds ids and counts only (`Audit/AuditLog.cs:34-39`); Admin user views carry no family data (`AdminUserEndpoints.cs:39-44,57`) |
| D | Flooding child changes | 10 children per family under a row lock (`FamilyEndpoints.cs:74-78`); **no rate limit on changes (F2)** |
| E | A child leaving Kids Zone | PIN stored hashed, checked under a row lock, locked after 5 wrong (`KidsZone/KidsZonePinService.cs`); **the lock doesn't grow (F3)** |

**F1 (Medium). Deletion.** There's no account or family deletion yet (`Endpoints/UserEndpoints.cs:13-14`). Removing a child keeps the parent's group-move events ("Month 6 → Month 7", with dates), from which the child's birth month can be worked out. **Planned:** the personal-data framework (Sprint 11, step 13) adds `DELETE /users/me`. Removing the last child should also clear those events.

**F2 (Medium). Child changes aren't rate-limited.** Each edit reconciles groups and writes events. Editing a birth month again and again joins a parent to each Monthly group in turn, and the events grow without limit. Birth dates are self-reported by design, so this doesn't expose another family's data. **Planned:** a per-user limit on child changes and a cap on the "recent moves" list.

**F6 (Medium). Stubs that could ship.** `settingsApi.ts:12` and `videoFeedApi.ts:31` use their in-browser stubs in every build. The stubs pull in `stubAuthApi`, which holds the demo account. Nothing outside tests uses them yet, so they aren't in today's bundle. Once a page uses them, they would be. **Planned:** switch them to the real client unless `MODE === 'test'`, like the other API layers, when the swipe feed screen is built.

## 3. Uploads

**Assets:** videos that haven't passed review (they could show a child, or be unsafe); the Bunny API key, CDN token key and webhook key; review decisions.
**Attackers:** an uploader trying to get round review; someone forging Bunny's callback; a member trying to watch videos they shouldn't.
**Entry points:** `POST /videos` (upload link), the browser's tus upload to Bunny, `POST /videos/webhook`, `/videos/{id}`, `/videos/{id}/playback`, the moderation endpoints.

| STRIDE | Threat | Defence in place |
|---|---|---|
| S | Forged callback | Signature required, constant-time compare (`Videos/BunnyWebhook.cs:31-34`); library id checked (`:40`); old or future callbacks refused (`:43`) |
| T | Lying about the file | Size and length checked after processing, refused copies deleted (`Videos/VideoRules.cs:62-71`, `Videos/VideoService.cs:200`); type and extension allow-list (`VideoRules.cs:25-39`) |
| T | Replacing a file after approval | **Upload links last 2 hours (U2)** |
| R | Denying a decision | Reviews and removals write evidence and audit rows in one transaction |
| I | Watching unpublished videos | Others' unpublished videos are `404` (`VideoRules.cs:89-95`); **membership isn't checked for published ones (U3)** |
| I | Secrets | Keys only from env vars, required at startup (`Videos/BunnyStreamProvider.cs:36-43`); the API key never reaches the browser |
| I | Callback bodies in logs | Never logged; 64 KB cap (`Endpoints/VideoEndpoints.cs:95-111`) |
| D | Upload flooding | 5 uploads per day per creator under an advisory lock (`VideoService.cs:99,342-353`) |
| E | Uploading without the role | Mentor, Specialist or Admin, not suspended, verified, house rules accepted, a member (`VideoService.cs:64-72`) |

**U1 (High). Rejected or removed videos stay playable by their uploader.** `VideoRules.CanWatch` (`Videos/VideoRules.cs:101-107`) lets the uploader watch any of their videos except ones not yet processed or failed, so it includes `Rejected` and `Removed`. The playback link is an ordinary signed CDN link that works for anyone holding it, and the uploader can get a fresh one every hour. Something reviewers refused or took down, possibly for child safety, keeps being served from our CDN to anyone the uploader shares the link with. **Fix:** no playback for the uploader's `Rejected` or `Removed` videos (the details and the reason stay visible to them).

**U2 (High, unconfirmed with Bunny). An upload link may outlive the upload.** The tus signature (`Videos/BunnyStreamProvider.cs:55-67`) covers the video id and an expiry 120 minutes ahead (`appsettings.json:51`). Once a video is past processing, callbacks are ignored (`VideoService.cs:150`). Approval checks only `SubmittedAt` (`PublishingService.cs:79`), which a second upload doesn't change. If Bunny accepts a second upload to the same video, a creator could get a harmless video approved within 2 hours and then replace the file without review. **Fix:**
- shorten the link to the time an upload needs (`Video:UploadLinkMinutes`, about 30 minutes);
- before publishing, read the video from Bunny and refuse if its file changed after processing.

**U3 (Medium). Membership isn't checked for watching.** `PublishingService.CanSee` and `CanWatch` (`Videos/PublishingService.cs:33-40`) check uploader, reviewer, block and status, but not membership. Only the list checks membership (`:61`). SPEC.md already says "being built" (video viewing plan, step 4).

**U4 (Medium, functional).** `web/src/api/uploadFile.ts:45-49` sends one multipart POST and ignores the tus headers the API returns, so uploads to Bunny would fail. Needs a tus client before Bunny goes live.

## 4. The AI Family Assistant (design, not built)

**Assets:** parents' questions (which may describe a child's health or a family's situation); the system prompt; the Azure OpenAI and Content Safety keys; the reviewed resource library; the assistant's trustworthiness.
**Attackers:** a parent (or someone using their session) trying to make the assistant say something harmful or ignore its instructions; someone trying to read another parent's conversations; an attacker running up the AI bill.
**Entry points (planned):** `/assistant/conversations…`, `/assistant/messages/{id}/feedback` and `/report`, `/resources/search`, `/admin/assistant/…`, the CI eval workflow.

| STRIDE | Threat | Defence in the design (SPEC.md Sprint 11) |
|---|---|---|
| S | Reading another parent's conversation | Conversations are the parent's own; anyone else's is `404` |
| T | Prompt injection in the question | Prompt Shields on every question; safety rules in code, not only in the prompt; answers checked after the call |
| T | Injection through resources | Resources are written and reviewed by Admins; only Reviewed ones are searched; their text goes in a fixed format after the system prompt |
| T | A prompt change weakening safety | Prompts are repo files reviewed in pull requests; the 50-question eval runs in CI and must pass in the app before a version goes live |
| R | Denying what was answered | Every answer records its prompt version, outcome and cited resources |
| I | Family details sent to Azure | Only the age range is sent as context; personal details in the question need confirming; country and names never sent |
| I | Questions kept by Azure | **Depends on Azure abuse-monitoring settings (A1)** |
| I | Chat text in logs | Never logged, audited or put in notifications; reports share one copied Q&A, with consent |
| D | Running up cost | 100 questions a day and 20 an hour per parent; 500 output tokens per reply; 20-second limit |
| E | Getting harmful content out | Content Safety on question and answer (stricter on answers); fixed safe guidance for danger topics; links and citations limited to given resources; fails closed when a check is down |

**A1 (Medium).** Azure OpenAI and Content Safety may keep what's sent for abuse monitoring unless the account is exempted. Questions can describe a child's health. **Decision needed** before launch (Sprint 11 Q7 and Q9); the answer goes in the privacy notice.

**A3 (Low).** The live eval job holds Azure keys. **Design rule:** it runs on `pull_request` (no secrets for forks), never `pull_request_target`, and never prints model output or secrets.

## 5. Cross-cutting

- **X2 (Medium):** no HSTS, CSP, `nosniff`, `Referrer-Policy` or `frame-ancestors` (`Program.cs:94-98` has only `UseHttpsRedirection`). Step 4 of this request adds them in one middleware. The API will also serve the web app, so the same headers cover both.
- **X3 (Medium):** no dependency or secret scanning. Step 2 adds gitleaks, `dotnet list package --vulnerable`, `npm audit`, CodeQL, dependency review and Dependabot.
- **X4 (Medium):** `Video:Provider` and `Calls:Provider` default to `Fake` (`Program.cs:52,66`), so a production deploy that forgets the setting starts up with in-memory fakes. Fixed with X1: outside Development and tests, the API refuses to start with a Fake provider or the log email sender.
- **X5 (Medium):** Data Protection keys (cookies, bearer tokens, reset links) aren't persisted. In containers or with more than one instance, a restart signs everyone out and breaks links. Sprint 0 puts the key ring in Blob Storage, protected by Key Vault (DECISIONS.md 2).
- **X6 (Medium):** rate limits use `RemoteIpAddress` with no forwarded-headers setup (`AuthSetup.cs:101-104`). Behind the gateway every user shares one IP. Sprint 0 adds forwarded headers with the gateway as the only known proxy. Never trust `X-Forwarded-For` without it.
- **Committed config:** only the local development database password (`village_dev`) is in the repo (allowed in `.gitleaks.toml`). `.env` is git-ignored.

## Scanner results (23 December 2026)

| Scanner | Result |
|---|---|
| gitleaks 8.30.1, whole git history (29 commits) | No leaks |
| gitleaks, working folder (uncommitted work) | 2 hits, both made-up test values (`BunnyStreamProviderTests.cs`, `CallProviderTests.cs`); marked `gitleaks:allow` on those lines only |
| `dotnet list package --vulnerable --include-transitive` | **D1:** `Microsoft.Extensions.Identity.Core` 11.0.0 high (GHSA-fq9x-gv3c-8fxr); it and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 11.0.0 moderate (GHSA-47j5-f64q-w7xc). Both fixed in 11.0.1 |
| `npm audit` (web) | 0 vulnerabilities |
| CodeQL, dependency review | Run on GitHub only (first results after the workflows are pushed) |

**D1 (High).** Two ASP.NET Core denial-of-service advisories affect 11.0.0. The NuGet scan reports them through the Identity packages, but the flaw is in the shared ASP.NET Core runtime, so the fix is both: the NuGet packages to 11.0.1, and the SDK/runtime to 11.0.1 or later (locally `dotnet --version` is 11.0.100, whose runtime is 11.0.0; production images must use the 11.0.1+ runtime).

## Questions

1. **L1 (lockout):** count failures per email and per IP and slow down instead of locking, or keep the lock and add a challenge (for example a CAPTCHA) after repeated failures?
2. **L2 (listing emails):** make login and register answers identical for known and unknown emails? It means register can no longer say "that email is already registered".
