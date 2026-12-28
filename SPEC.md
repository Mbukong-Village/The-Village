# SPEC — Sprint 1: Authentication & User Management

Scope: Sprint 1 of `mvp.md`. Sprint 0 constraints: Azure hosting, Terraform-managed infra, all calls routed through the API Gateway.
**Exit criteria:** a user can create an account, log in, and log out.

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 1 | **Register:** As a visitor, I want to create an account with email, password, date of birth and my role (Parent, Mentor or Specialist) so I can use the app. | Email is unique; password ≥ 8 chars with upper, lower, digit and symbol; date of birth required; anyone under 10 is refused and told a parent must add them; Parent is granted at once, Mentor or Specialist creates a pending role request; the account is active at once and the web app logs the new user in (email verification is off by default; with `Auth:RequireEmailVerification` on, a verification email is sent and the account stays `pending` until verified; emails on the `Admin:Emails` list must always verify). |
| 2 | **Login:** As a user, I want to log in so I can reach my account. | When verification is on, only verified accounts can log in; web gets an HttpOnly session cookie, mobile gets an access token and a refresh token; a wrong password gives a generic error; 5 failures lock the account for 15 min; more than 10 attempts a minute from one IP get `429`. |
| 3 | **Logout:** As a user, I want to log out so no one else can use my session. | Web: the cookie is cleared. Mobile: refresh tokens on all the user's devices stop working (access tokens expire within 15 min). Protected calls then return 401. |
| 4 | **Forgot password:** As a user, I want to reset a forgotten password by email. | The response is the same whether or not the email exists; the link is single-use and expires in 30 min; a reset revokes all sessions. |
| 5 | **Profile setup:** As a new user, I want to complete my profile after first login so others know who I am. | First name, last name and display name required; phone and photo optional; `profile_completed_at` is set; the user is sent to setup until it's done; the profile can be edited later. |
| 6 | **Child profiles:** As a parent, I want to add and manage my children's profiles so they are part of the community. | *Built in Sprint 2 (stories 10–14), with a nickname and birth month and year instead of names and a full date of birth.* Only Parents can add them; children have no email or login; only the parent can view, edit or delete them; deleting the parent's account deletes them. |
| 7 | **Child turns 10:** As a parent, I want to decide what happens to my child's profile when they turn 10. | On or after the 10th birthday the parent is asked to **keep** it (no further prompts), **upgrade** it (parent enters the child's email; a new account is created with the profile data, the child gets a set-password link, and the child profile is removed), or **delete** it. |
| 8 | **Approve roles:** As an Admin, I want to approve or reject Mentor and Specialist requests so only trusted people get those roles. | Admins see pending requests; approving grants the role (recording who and when); rejecting records who and when; Specialist credentials are checked outside the app. *Built for Specialists (December 2026): `GET /users?requests=pending` lists people waiting (each person carries `pendingRoles`), granting the role with `PUT /users/{id}/roles` approves, and `POST /users/{id}/role-requests/{role}/reject` rejects with a reason kept only in the audit log; the Admin page's People section has Approve and Reject. Mentors apply through Mentor applications (Sprint 7), which have no screen yet.* |
| 9 | **Manage roles:** As an Admin, I want to see all users and change their roles. | Only Admins can list users or change roles (Parents and others get `403`); the new list replaces the old one; Admin can't be added or removed this way; granting a requested role approves the request. *Built (December 2026): the Admin page's People section lists and searches people, suspends and lifts, sends reset links and changes roles (Parent, Mentor, Specialist, Moderator; Admin and Creator are shown and left as they are).* |

## Roles

- **Parent:** picked at sign-up and granted at once. Manages their own profile and child profiles.
- **Mentor:** a community volunteer (e.g. doula, coach). Needs Admin approval. No extra permissions in Sprint 1.
- **Specialist:** works with children under 10 (e.g. pediatrician, newborn nurse, delivery doctor). Needs Admin approval after an outside credential check. No extra permissions in Sprint 1.
- **Moderator:** can suspend or unsuspend users. Granted by an Admin. (User listing is Admin-only for now.)
- **Admin:** everything, including granting roles and approving role requests. Set only by the app owners and team through configuration (`Admin:Emails`), never through the app.
- A user can hold several roles (e.g. Parent and Specialist). Every user can manage their own account and profile; someone with only a pending request has no role yet. *Unverified* is an account status, not a role.

## API endpoints (all under `/api/v1`, JSON)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| POST | `/auth/register` | — | Create account; returns `status` `active`, or `pending_verification` (and sends the email) when verification is required |
| POST | `/auth/verify-email` | — | Confirm email with a token |
| POST | `/auth/login` | — | `?useCookies=true`: set session cookie (web). Otherwise return access token (15 min) and refresh token (14 days; 21 days from sign-in for Parents and Specialists) |
| POST | `/auth/refresh` | refresh | Rotate tokens |
| POST | `/auth/logout` | cookie / bearer | Clear cookie; invalidate refresh tokens |
| POST | `/auth/forgot-password` | — | Email a reset link |
| POST | `/auth/reset-password` | — | Set a new password with a token |
| GET / PUT | `/users/me` | cookie / bearer | Read / update own account and profile |
| | `/family/children…` | cookie / bearer | Child profiles: built in Sprint 2 (see below) |
| POST | `/family/children/{id}/keep` | cookie / bearer | Keep as child profile after age 10 (not built yet) |
| POST | `/family/children/{id}/upgrade` | cookie / bearer | Turn into the child's own account (age 10+, not built yet) |
| GET | `/users?page=&pageSize=&q=&status=&requests=` · `/users/{id}` | Admin | List / view users, oldest first; `q` finds part of an email or display name (any case, at most 200 characters), `status` is `pending`, `active` or `suspended`, `requests=pending` keeps people with a role request waiting; anything else is `400`. Each person carries `pendingRoles` |
| PATCH | `/users/{id}/status` | Mod, Admin | `{ status: suspended \| active, reason }` (1–500 characters, kept only in the audit log as `moderation.user.suspended` / `lifted`). Built: the person stays signed in and can read, but can't write (`403 AccountSuspended`); `403 CannotChangeOwnStatus`, `403 CannotSuspendAdmin`; system accounts `404`; the same status again changes nothing. Time limits, notices and appeals come with the moderation sprint |
| POST | `/users/{id}/password-reset` | Admin | Email the person the same reset link as forgot-password (`204`); nothing changes until they use it. `409 EmailNotVerified` (with verification on), `404` for system accounts; at most 3 per person an hour (`429 TooManyResets`) and 20 per Admin an hour. Audited as `user.password_reset.sent`, without the link |
| GET | `/roles` | Admin | List roles |
| PUT | `/users/{id}/roles` | Admin | Replace a user's roles, e.g. `["Parent","Specialist"]` (not Admin) |
| POST | `/users/{id}/role-requests/{role}/reject` | Admin | `{ reason }` (1–500 characters, kept only in the audit log as `user.role_request.rejected`): closes a pending role request (`204`); none pending for that role is `404` |
| GET | `/role-requests` | Admin | List role requests (filter by status) |
| POST | `/role-requests/{id}/approve` · `/reject` | Admin | Approve or reject a request |

Web clients use Identity's session cookie (HttpOnly, Secure, SameSite=Lax, 14 days sliding; Parents and Specialists 21 days from sign-in, see Decision 7). Mobile clients send `Authorization: Bearer`. Every endpoint accepts either. Rate limits per IP: login 10/min, register 5/hour, forgot-password 5/hour. CORS allows only origins in `Cors:AllowedOrigins`, with credentials. Until email is wired up, verification and reset links are written to the API log.

## Database tables (PostgreSQL)

- **users:** `id` (uuid PK), `email` (unique), `password_hash`, `status` (pending / active / suspended), `email_verified_at`, `failed_logins`, `locked_until`, `last_login_at`, `created_at`, `updated_at`
- **profiles:** `user_id` (PK, FK users), `first_name`, `last_name`, `display_name`, `date_of_birth`, `phone` (null), `avatar_url` (null), `bio` (null), `profile_completed_at`, `created_at`, `updated_at`
- **child_profiles:** replaced in Sprint 2 by `families` and `children` (see below).
- **roles:** `id`, `name` (unique), `description`. Seeded: Parent, Mentor, Specialist, Moderator, Admin
- **role_requests:** `id`, `user_id`, `role_id`, `status` (pending / approved / rejected), `reviewed_by` (null), `reviewed_at` (null), `created_at`. **Sprint 7 (decided):** for Mentors this is replaced by Mentor applications (see Sprint 7); it stays for Specialists.
- **user_roles:** `user_id`, `role_id` (composite PK), `granted_by`, `granted_at`
- **refresh_tokens:** `id`, `user_id`, `token_hash`, `expires_at`, `revoked_at`, `created_at` (unused while Identity's built-in tokens are used; kept for per-device logout later)

## Decisions

1. One community: the app is the village. There is no village entity, and roles are app-wide.
2. Roles are Parent, Mentor, Specialist, Moderator and Admin. Users pick Parent, Mentor or Specialist at sign-up; Mentor and Specialist need Admin approval. Only Parents manage child profiles; children have no login.
3. Anyone under 10 (by date of birth) must be a child profile under a parent.
4. Sign-in is email and password only. *Changed in Sprint 3:* email verification is off by default (`Auth:RequireEmailVerification=false`), so new accounts can use the app straight away; the verify-email flow stays and is switched back on with that setting. Emails on the Admin list must still verify before they get Admin.
5. Identity is our own: ASP.NET Core Identity (no Entra External ID), using its built-in cookie for web and its bearer/refresh tokens for mobile. Tokens are opaque (Data Protection), not JWTs, so production needs a shared, persisted Data Protection key ring. Verification, reset and set-password links use Identity's token providers, so no token table is needed for them.
6. Tokens: access 15 min, refresh 14 days. Lockout: 15 min after 5 failed logins. Password: 8+ characters with an uppercase letter, a lowercase letter, a digit and a symbol.
7. **Staying signed in (decided December 2026, built):** Parents and Specialists sign in once and aren't asked again for **21 days from that sign-in** (`Auth:LongSessionDays`), on the web (the cookie) and on phones (refresh tokens keep the sign-in time, so refreshing never extends it). It is absolute: using the app doesn't extend it. Anyone who also holds Admin or Moderator, and everyone else (Mentors), keeps the 14-day session renewed while in use. Signing out, a password reset or a lock still end it at once. Roles are read at sign-in for the cookie (a Parent made Moderator keeps the 21 days until they next sign in) and at each refresh for tokens. Data Protection keys are kept in the database (`data_protection_keys`), so restarts and extra instances don't sign anyone out. Built in `Auth/SessionLifetime.cs`; tests in `SessionLifetimeTests`.
8. Stack: Azure Database for PostgreSQL (EF Core + Npgsql); Azure Communication Services for email (built December 2026 as `Email:Provider=Azure`; the default `Log` writes links to the log in Development only).
9. Clients: web now, mobile later.
10. At 10, the parent chooses to keep, upgrade or delete the child profile.
11. One managing parent per family: each child profile has exactly one parent account. Other adults can have their own accounts but no access to the children.
12. Admins are chosen by the app owners and team only: the `Admin:Emails` config list (Azure app settings in production). On startup the API gives Admin to verified users on the list and removes it from everyone else. Role changes reach web sessions within about a minute and mobile access tokens within 15 minutes.

---

# SPEC: Sprint 2: Family Profiles & Journey Engine (built)

Scope (from `mvp.md`): Child Profile Screen and Family Dashboard; Family Journey Service and Age Calculation Engine; Family Database and Child Profile APIs. **Exit criteria:** a Parent can create child profiles and assign age ranges. Built on `development-branch` (PR #4).

Only users with the **Parent** role can use these features (the `ParentOnly` policy); everyone else gets `403`.

## Decisions (answered in review)

1. **Privacy first:** a child is a **nickname** plus **birth month and year** (for an expected baby, the due month and year). No names, no full date of birth.
2. **Ages are calculated, never stored**, by the `AgeCalculationEngine` from the birth month and today's date in **UTC** (from an injected `TimeProvider`). A child born this month is 0 months; a month in the future means Expecting. Children aged **0–17** can be added; 18 or older, or due more than 9 months ahead, is refused. A child who turns 18 after being added is shown as "18+" with no range or stage.
3. **One family per parent**, created the first time the parent opens the dashboard (or adds a child). At most **10 children** per family. Removing a child is **permanent**.
4. **Monthly groups follow the child's current age**, so parents move every month; there are no birth-month cohorts. One membership per parent and group: two children of the same age mean one group. A parent who leaves a group (opt-out) is never added back to it automatically; leaving one month doesn't block the next.
5. **Moves happen on the 1st of each month** (only the birth month is stored). A daily job keeps everyone right; no notifications in Sprint 2: the dashboard shows recent moves instead.
6. **Groups never reveal other members or child details.** Parents see only their own groups and moves.

## Age ranges

The engine and the seeded journey stages use the same boundaries (months, inclusive):

| Key | Label | Months | Journey stage |
|-----|-------|--------|---------------|
| `expecting` | Expecting | due month in the future | 1 |
| `0-11m` | 0–11 months | 0–11 | 2 |
| `12-35m` | 12–35 months | 12–35 | 3 |
| `3-5y` | 3–5 years | 36–71 | 4 |
| `6-8y` | 6–8 years | 72–107 | 5 |
| `9-12y` | 9–12 years | 108–155 | 6 |
| `13-17y` | 13–17 years | 156–215 | 7 |

Labels read "0 months", "1 month", "1 year", "2 years 3 months" or "Expecting". Stage names, summaries and milestones live in the database (`journey_stages`, `journey_milestones`), so the content team can change them without a code change. The seed (`api/Api/Data/JourneySeed.cs`) has a written first draft, for the content team to check: a two-sentence summary and one milestone per stage (general guidance, not medical advice; the youngest stages add "Every child develops at their own pace").

## Monthly groups

Monthly groups are **communities of kind `monthly`** (the same table Sprint 3 uses for Topic communities):
- "Expecting", then "Month 0" to "Month N", then one community per age range that extends past month N (with N = 35: 3–5, 6–8, 9–12 and 13–17 years): 41 in all.
- N is the setting **`Cohorts:HighestMonth`** (default 35). The API syncs the communities with it at startup: missing ones are created, unused ones marked inactive (never deleted).

**`CohortService.Reconcile(familyId)`** works out, from the engine, which Monthly community each child belongs to, then adds missing memberships, ends ones that no longer apply (including those only a removed child caused) and reopens a left one when a sibling reaches it, never one the parent opted out of. Each change is recorded as a move event (from, to, date; a join has no "from", a leave no "to"). Running it twice gives the same result.

It runs after a child is added, edited or removed, when the dashboard or groups load, and in a **daily job at 02:00 UTC** (`Cohorts:RunAtUtc`) that goes through every family in batches (`Cohorts:BatchSize`, 200). On startup the job catches up if its last run (`scheduled_job_runs`) was over a day ago. The job sits behind `ICohortReconcileJob`, so an Azure Functions timer can call it instead (`Cohorts:ScheduleEnabled=false`). Two copies running at once are safe: the unique index on (parent, community) rejects a second insert, Postgres's `xmin` row version rejects a second update, and the slower copy rolls back and re-plans.

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 10 | **Add a child:** As a Parent, I want to add my child, or a baby we're expecting. | Nickname 1–50 characters after trimming; birth (or due) month and year; an "Expecting a baby" switch turns the pickers into due month and year. Birth month not in the future and under 18; due date after this month and at most 9 months ahead. At most 10 children. Clear messages next to the fields. |
| 11 | **View a child:** As a Parent, I want to see one child's profile. | Only the managing parent can; another family's child returns `404` (not `403`), so its existence isn't revealed. Shows the age label, age range and journey stage. |
| 12 | **Edit a child:** As a Parent, I want to correct my child's details. | Same rules as adding; age, range and groups update at once. |
| 13 | **Remove a child:** As a Parent, I want to remove a profile. | A confirmation explains it is deleted permanently; removing ends the groups only that child caused. |
| 14 | **Privacy note:** As a Parent, I want to know what is stored. | The form says only a nickname and month and year are kept, why, and that other parents never see them. Nicknames are never written to logs or error messages. |
| 15 | **Family dashboard:** As a Parent, I want to see my family at a glance after logging in. | Greeting, profile summary, one card per child (nickname, age label, age range, stage name and summary, its milestone), Add child; a friendly empty state with "Add your first child"; skeletons while loading and Try again on errors; one column on phones. |
| 16 | **Your groups:** As a Parent, I want to see my groups and recent moves. | Lists current groups and a note for each change in the last 30 days, e.g. "You moved to Month 7 this month". No members, no child details. |
| 17 | **Move automatically:** As a Parent, I want to move groups as my child grows, without doing anything. | Done by the daily job and on every change, as above. An Admin can run the job by hand. |

## API endpoints (all under `/api/v1`)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| GET / POST | `/family/children` | Parent | List (oldest first, expected babies last) / add a child |
| GET / PUT / DELETE | `/family/children/{id}` | Parent | View / edit / remove one of your children (`404` otherwise) |
| GET | `/family/dashboard` | Parent | Display name and, per child: nickname, age label, age range, stage name and summary, the stage's milestone. Creates the family on first call. |
| GET | `/family/groups` | Parent | Current groups (`id`, `name`, `kind`, `joinedAt`) and moves in the last 30 days (`from`, `to`, `movedOn`) |
| POST | `/admin/cohorts/reconcile` | Admin | Run the daily job now; returns `{ families, moves, failed }` only |

A child in a response: `id`, `nickname`, `birthYear`, `birthMonth`, `isExpecting`, `ageInMonths` (null while expecting), `ageLabel`, `ageRange` (`key`, `label`), `journeyStage` (`id`, `name`), `createdAt`. Errors are problem+json: `400` with field errors, `404 child_not_found`, `409 child_limit_reached`.

## Database (PostgreSQL)

- **families:** `id`, `owner_user_id` (unique, FK users, cascade), `created_at`.
- **children:** `id` (uuid), `family_id` (FK, cascade), `nickname` (≤ 50), `birth_year`, `birth_month` (check 1–12), `is_expecting`, `created_at`. No age or range is stored.
- **journey_stages:** `id`, `name`, `min_age_months`, `max_age_months` (inclusive; null for Expecting), `summary`. **journey_milestones:** `id`, `stage_id` (FK, cascade), `title`, `description`. Seeded: 7 stages, one milestone each (id = stage id × 10 + 1), with fixed IDs.
- **communities:** `id`, `key` (unique; e.g. `month-7`, null for Topic), `name`, `description`, `kind` (`Monthly` / `Topic`), `month_number`, `sort_order`, `is_active`, `archived_at`, `created_by_user_id`, `created_at`.
- **community_memberships:** `id`, `user_id`, `community_id`, `joined_at`, `left_at` (null while current), `opted_out`, `source` (`Auto` / `Joined`); unique (`user_id`, `community_id`); `xmin` as row version.
- **cohort_move_events:** `id`, `user_id`, `from_community_id` (null for a join), `to_community_id` (null for a leave), `moved_on`, `created_at`.
- **scheduled_job_runs:** `job_name` (PK), `last_completed_at`.

## Still open from Sprint 2

1. **Turning 10:** build Sprint 1 Story 7 (keep, upgrade or delete) now that 10–17-year-olds can be added?
2. **Support access:** should Admins or Moderators ever see a family's children, for support?
3. **Non-Parents:** can a Mentor or Specialist who is also a parent add the Parent role themselves? (Today they see a short explanation on the dashboard.)
4. **Journey content (decided December 2026):** one milestone per stage; a first draft is written and the content team checks it.
5. **Time zone:** ages and moves use UTC. Is that acceptable for families far from UTC (a move can show up to a day early or late)?
6. **Platform:** `mvp.md` staffs a React Native developer; Sprint 2 was built for web. When does mobile start?
7. **Opting out:** the data supports it, but there is no "leave group" button yet. It arrives with Sprint 3's Leave.

---

# SPEC: Sprint 3: Community Foundation (partly built)

Scope (from `mvp.md`): **Frontend:** Community List, Group Detail, Community Discovery. **App tier:** Community Logic, Membership Workflows. **Backend:** Community Service, Group APIs. **Deliverables:** Join Community, Leave Community, Browse Communities.

**Built:** browse, search, detail, suggestions, "my communities", Join and Leave (API and web), with membership events and age-range tags. **Not built yet:** the Admin endpoints (create, edit, archive, restore) (Stories 26–27). The audit log they need was built with Sprint 4 (see Sprint 4, "Database"). Answers given in review are marked **(decided)**; guesses still waiting for an answer are marked **(assumed, Qn)**.

## How Sprint 2's monthly groups become communities

They already were: Sprint 2 built the Monthly groups in the `communities` table with kind `Monthly`, so Sprint 3 needed **no rename or data migration**. Sprint 3 added:
- **Topic communities.** Eight are seeded with fixed ids and written descriptions (`Data/CommunitySeed.cs`): Sleep, Feeding and Nutrition, Potty Training, Working Parents, Starting School, Screen Time, Health and Wellbeing, Parent Self-care. Admins will create more once the Admin endpoints exist.
- **Age-range tags** on communities (`0-11m`, `12-35m`, `3-5y`, ...; the same ranges as the journey engine), used by the age filter and by suggestions.
- browsing, searching, a detail page, suggestions, and **Join / Leave** for both kinds, with member counts.

The daily job keeps maintaining Monthly memberships exactly as in Sprint 2. Topic memberships are never touched by it.

## Rules

1. **Two kinds:** Monthly (age-based, maintained by the system) and Topic (subject-based, joined by choice).
2. **Admins create communities.** Admins will create, edit and archive Topic communities only (`409 not_a_topic` for a Monthly one). Monthly communities come from the `Cohorts:HighestMonth` setting, not from Admins (assumed, Q1).
3. **Topic communities are joined instantly:** no approval, no waiting list.
4. **Leaving a Monthly community stops automatic adding** (`opted_out = true`), and the daily job respects it. The parent can **rejoin only a Monthly community that matches one of their children's current age** (`409 age_mismatch` otherwise); rejoining clears the opt-out. When the child grows past it, the membership ends as usual. Every Monthly community is listed, but only the parent's own month offers Join (decided).
5. **Members are never listed, only counted.** No endpoint returns who is in a community.
6. **Who can use communities (decided):** Parents see both kinds. Mentors, Specialists, Moderators and Admins see Topic communities only; Monthly communities are `404` for them. Accounts with no approved role yet (for example a pending Mentor) get `403`, and the web app says communities open once the account is approved.
7. **Archiving (decided):** archived communities are hidden from every list and are `404` everywhere, including Join. Archiving will end every current membership (recorded with cause `Archive`); restoring brings the community back, and anyone can rejoin.
8. **Every join and leave is recorded** in `community_membership_events`: cause `Manual` (the parent), `Automatic` (the daily job) or `Archive`.

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 18 | **Browse communities:** As a member, I want to see the communities I can join. | A paged list (20 per page) sorted by name with numbers in order (Month 2 before Month 10), with name, kind, short description, age tags, member count and whether I'm a member. Filter by kind and by age range. | Built |
| 19 | **Search:** As a member, I want to find a community by name or topic. | Case-insensitive search on name and description; 2–100 characters; results paged like the list; an empty result says so. The web app searches 0.5 s after typing stops. | Built |
| 20 | **Community detail:** As a member, I want to see what a community is about before joining. | Name, kind, description, age tags, member count and my status: member, opted out (Rejoin), can join, or why I can't (e.g. "For parents of children aged 7 months"). Monthly communities explain: "You are added automatically as your child grows. If you leave, we will not add you again." Never a member list. Below it, the Sprint 4 Post Feed (it replaced the empty "Posts" panel). Unknown or archived: "This community isn't available". | Built |
| 21 | **Discovery:** As a parent, I want suggestions. | "Suggested for you": Topic communities tagged with one of my children's age ranges that I'm not in, most members first, at most 6. None without children. No archived communities. | Built |
| 22 | **Join a Topic community:** As a member, I want to join with one tap. | Joins at once; joining again does nothing; the count goes up by one. The web app updates straight away and rolls back with a message if the request fails. | Built |
| 23 | **Leave a community:** As a member, I want to leave a community I don't want. | Asks for confirmation. Topic: the membership ends; I can rejoin any time. Monthly: the membership ends and I'm not added back automatically. The count goes down by one; leaving twice is not an error. | Built |
| 24 | **Rejoin a Monthly community:** As a parent, I want to go back to my child's age group. | Allowed only while one of my children is that age (`409 age_mismatch` otherwise); clears the opt-out. | Built |
| 25 | **My communities:** As a member, I want to see every community I'm in. | Monthly first (with a small "Monthly" label), then Topic by name. The dashboard keeps "Your groups"; each group opens its community page. | Built |
| 26 | **Create and edit (Admin):** As an Admin, I want to create and edit Topic communities. | Name (unique ignoring case, 3–60 characters), description (up to 500), age tags. Only Admins (`403` otherwise). Every Admin action goes in an audit log. | Not built |
| 27 | **Archive and restore (Admin):** As an Admin, I want to archive a community. | `DELETE` archives instead of deleting: ends every current membership (recorded), hides the community. Restore brings it back. Audited. | Not built |

## API endpoints (all under `/api/v1`)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| GET | `/communities?q=&kind=&ageRange=&page=&pageSize=` | community role | Browse and search (Stories 18–19). `kind` is `monthly` or `topic`; `pageSize` 1–50, default 20 |
| GET | `/communities/{id}` | community role | Detail with member count and my status (Story 20) |
| GET | `/communities/mine` | community role | Every community I'm in (Story 25) |
| GET | `/communities/suggested` | community role | Suggestions (Story 21) |
| POST | `/communities/{id}/join` | community role | Join a Topic, or rejoin a matching Monthly (Stories 22, 24). Rate-limited |
| POST | `/communities/{id}/leave` | community role | Leave; for Monthly also opts out (Story 23). Rate-limited |
| POST | `/admin/communities` | Admin | Create a Topic community (Story 26). **Not built** |
| PUT | `/admin/communities/{id}` | Admin | Edit a Topic community (Story 26). **Not built** |
| DELETE | `/admin/communities/{id}` | Admin | Archive (Story 27). **Not built** |
| POST | `/admin/communities/{id}/restore` | Admin | Restore (Story 27). **Not built** |

"Community role" is the `CommunityMember` policy: Parent, Mentor, Specialist, Moderator or Admin. Join and leave share a per-user limit, `RateLimits:MembershipChangesPerMinute` (30).

A community in a response: `id`, `name`, `description`, `kind` (`monthly` / `topic`), `ageRanges` (tag codes), `memberCount`, `isMember`, `myStatus` (`member` / `optedOut` / `canJoin` / `notEligible`), `ageLabel` (Monthly only, e.g. "7 months") and `createdAt`. Browse returns `{ page, pageSize, total, items }`; mine and suggested return `{ items }`; join and leave return the updated community. **No response ever contains members, user ids or child details.** Errors: `400` validation problems (`kind`, `q`, `ageRange`), `404 community_not_found` (unknown, archived, or Monthly for a non-parent), `409 age_mismatch`. Joining or leaving twice is not an error. `GET /family/groups` stays, and its group ids are community ids.

## Database (built)

- **communities:** trigram GIN indexes on `name` and `description` (`pg_trgm`) for search; a unique index on `lower(name)` for Topic communities; an ICU collation `natural_sort` (`und-u-kn-true`) so names sort with numbers in order. `archived_at` marks archived communities.
- **community_age_ranges:** `community_id`, `age_range_code` (checked against the engine's age ranges).
- **community_memberships:** no new columns. Topic joins use `source = Joined`; leaving sets `left_at` (and `opted_out` for Monthly). A partial index on `community_id` where `left_at is null` keeps member counts fast.
- **community_membership_events:** `user_id`, `community_id`, `type` (Joined / Left), `cause` (Manual / Automatic / Archive), `occurred_at`. `cohort_move_events` stays for the dashboard's move notes.
- **audit_log:** built (see Sprint 4, "Database"). It already records role changes and the manual reconcile run; the Admin community endpoints will add create, edit, archive and restore when they're built.

## Questions for you

1. **Monthly communities and Admins:** should Admins also be able to rename or describe the Monthly ones (e.g. a description for "Month 7"), or only Topic ones? Assumed: Topic only.
2. ~~Archive details~~ Decided: archived communities are hidden and `404`; Admins can restore.
3. ~~Who can browse and join~~ Decided: Parents see both kinds; Mentors and Specialists keep access to Topic communities only.
4. **Small counts:** a count of 1 or 2 in a Monthly community could identify a family. Show "Fewer than 5" below 5 members?
5. ~~Joining Monthly by hand~~ Decided: only the month matching a child's current age.
6. **Topic size:** any limit on how many Topic communities a parent can join?
7. **Search scope:** name and description, plus an age-range filter on tags. Are categories (e.g. Health, Sleep) also wanted?
8. **Platform:** web first again, with mobile later? (Built web first.)

---

# SPEC: Sprint 4: Community Posting System (partly built)

Scope (from `mvp.md`): **Frontend:** Post Feed, Comments, Reactions. **App tier:** Post Rules, Engagement Rules. **Backend:** Posts, Comments, Reactions. **Deliverables:** Create Post, Comment, Like, Share; first user testing begins.

**Status, December 2026.** Each story below is marked:
- **Built:** the API and the web app both do it.
- **Web only:** the web page is built and works with the in-browser stand-in (`web/src/api/stubPostApi.ts`), but its API endpoint isn't built yet, so in the running app it fails.
- **Not built.**

The rules are pure functions in `api/Api/Posting/PostingRules.cs` (unit-tested), applied by `PostService`, `EngagementService` and `PostReviewService`. The web stand-in follows the same rules and error shapes. Answers given in review are marked **(decided)**; guesses still waiting for an answer are marked **(assumed, Qn)** and listed at the end.

## Post rules

1. **Members only (decided).** Only a **current member** of a community can read its posts, or post, comment or like there. Sprint 3's visibility applies first: an unknown or archived community, or a Monthly one for a non-parent, is `404 CommunityNotFound`. A community the caller can see but hasn't joined is `403 NotAMember`, with the `communityId` and nothing about the post, so a shared link can offer Join.
2. **Losing membership means losing access.** Leaving, opting out of a Monthly community, or being moved on by the daily job ends access at once. Posts already written stay (assumed, Q5).
3. **Text only (decided).** Posts are 1–2,000 characters and comments 1–1,000, counted in code points after cleaning. Cleaning:
   - HTML tags and comments are removed;
   - control characters other than newline and tab are dropped;
   - line endings become `\n`;
   - the text is trimmed.

   Nothing is ever stored or shown as HTML: "3 < 5" and "<3" stay as typed. No images, files, polls or formatting.
4. **Links are plain text (decided).** No preview, no embed, not clickable.
5. **One level of comments (decided).** Comments have no replies.
6. **Who can post, comment and like (decided).** A person who:
   - holds a community role (the `CommunityMember` policy: Parents, approved Mentors and Specialists, Moderators, Admins);
   - is a current member of the community, which isn't archived (archived ones are read-only for their members: `403 CommunityArchived`);
   - isn't suspended (`403 AccountSuspended`);
   - has a verified email (`403 EmailUnverified`), **only when `Auth:RequireEmailVerification` is on** (decided December 2026, built): with verification off, as now, no link is ever sent, so unverified accounts post, comment and like freely. `/users/me` says `mustVerifyEmail: true` only when verification is on and the email isn't verified, and the web shows the verify banner only then;
   - has accepted the current house rules (`403 HouseRulesNotAccepted`).

   Reading needs only a community role and membership (decided). The web app shows the reason in place of the text box: a "Verify your email address to post" banner with **Send me a new link**, a note for suspended accounts, or the house rules with **I agree** at the first attempt.
7. **House rules.** One current version (placeholder text, seeded as version 1). Accepting records the version and time; accepting an old version is `409 HouseRulesOutdated`. A new version means accepting again. Who writes and publishes it: Q6.
8. **Authors are shown by display name only (decided).** Posts and comments show `author: { displayName }` (`PublicProfile`; "Village member" when none is set) and the time. They never show an email, real name, user id or anything about children. Role labels aren't shown (Q7).
9. **Editing (decided).** Only the author, at any time. The new text is cleaned and screened again, and the item shows "Edited". An edit can't take an item out of review.
10. **Deleting (decided).**
    - The author can delete their own post or comment. It's hidden at once (a post with its comments), and deleting a comment lowers the count.
    - Deletion is soft (`deleted_at`). The daily purge (`ContentPurgeJob`, 03:00 UTC, `Posting:RetentionDays` = 30) removes the row for good after 30 days, unless the item has an open report. For a post, that includes open reports on any of its comments.
    - Moderator deletion isn't built.
11. **Locking (decided).** Moderators and Admins can lock a post: it takes no new comments (`409 PostLocked`) but can still be liked. Built in `PostService.SetLockedAsync`; no endpoint yet.
12. **Never logged.** Post and comment text, like nicknames, never appears in logs or error messages; error details are fixed per code.
13. **Rate limits (decided), per user per hour:**
    - 5 posts and 30 comments (`RateLimits:PostsPerHour`, `RateLimits:CommentsPerHour`): counted from the database inside a transaction with an advisory lock, so two requests at once can't both slip through. Answered with `429 RateLimited`, a `Retry-After` header and `retryAfterSeconds`.
    - 120 likes and unlikes (`RateLimits:LikesPerHour`, the `Likes` request limiter): defined, but not yet attached because the like endpoints aren't built.

## Review before publishing (decided)

- **`Posting:ReviewAllPosts`** (**off by default since December 2026**, decided: Parents' posts in their groups publish at once; screening still refuses blocked words and holds flagged posts for a Moderator; `PostReviewTests` turn it on): when on, every new post, and every edit, waits for a Moderator before anyone else sees it.
  - It's `Pending`, and only its writer sees it, marked "Awaiting review".
  - Editing an approved post sends it back and hides it again.
  - Posts awaiting review take no comments or likes (`409 PostAwaitingReview`).
- **Comments are never held by this setting.** Screening still holds flagged comments, and comments with a picture always wait; both go to the comment queue (`/moderation/comments`, built December 2026, which answers Q19).
- **Screening** (`IContentScreeningService`; the stand-in `BasicContentScreeningService` uses the term lists in `Screening:BlockedTerms` / `FlaggedTerms`):
  - Blocked text: `422 ContentBlocked`, nothing saved.
  - Flagged text: held as `Pending` even when review is off, and marked `flaggedByScreening` in the queue.
  - A phone number, email address or street address without `confirmed: true`: `422 PersonalDetailsWarning` with `personalDetails` (`PhoneNumber` / `EmailAddress` / `StreetAddress`). The web app asks "Share personal details?" and sends again with `confirmed: true`.
- **The queue (Moderators and Admins, the `ModeratorOnly` policy):** waiting posts, oldest first by when they last entered review (`submitted_at`). Each shows the text, community name, writer's display name and `flaggedByScreening`.
- **Approve or Reject:**
  - Each decision names the version the Moderator saw (`submittedAt`). If the writer edited it since: `409 ChangedDuringReview`.
  - A decided post is `409 NotAwaitingReview`. Your own post: `403 CannotReviewOwn`.
  - Reject takes an optional plain-text reason of up to 500 characters (`400 ReasonTooLong`).
  - A rejected post is shown only to its writer, as `isRejected` with `rejectionReason`. It takes no comments or likes (`409 PostRejected`). Editing it sends it back for review and clears the reason.
- **Audit:** every decision is written to `audit_log` in the same transaction (`post.approved` / `post.rejected`, with the community id and whether a reason was given, never the text or the reason).
- **Not built yet:** the web review screen, "Not approved" in the web app, and a purge of rejected posts (they're kept indefinitely).

## Engagement rules

1. **Like is the only reaction (decided).** Posts and comments can both be liked (decided). Liking twice, or unliking what you don't like, changes nothing. Counts are kept on the row and updated in the same SQL statement as the like, so two at once can't lose a count. Built in the API for posts (`EngagementService`, no endpoint yet). Comment likes are web only: they need a `comment_likes` table and the code `CommentAwaitingReview`.
2. **Counts, not names.** `likeCount`, `commentCount` and `isLiked`. Nobody sees who liked something. A blocked person's like or comment still counts.
3. **Order.** Feed newest first, 20 at a time. Comments oldest first, 50 at a time. Both use a `?cursor=` from `nextCursor`. No ranking or pinning.
4. **Share (decided).** Share copies `{origin}/communities/{communityId}/posts/{postId}` and shows "Link copied". If the browser won't copy, the link is shown to copy by hand.
   - Only members can open it. A signed-out visitor logs in first.
   - A signed-in non-member sees "Join this community to view this post", naming the community, with Join. Nothing about the post is sent until they've joined.
5. **Notifications.** None yet. A minimal bell, "someone commented on your post", was chosen; see "Planned".

## Blocking and reporting

- **Blocking (decided).** Blocking the author of a post or comment you can see reveals no user id. From then on neither person sees the other's posts or comments anywhere, and blocking a post's author also hides that post's comments. You can't block yourself (`403 CannotBlockSelf`). Blocked people aren't told. Built in `PostService.BlockAuthorAsync` and `UnblockAsync`; no endpoints yet, and no "My blocks" list.
- **Reporting.** Any member can report a post or comment with a reason (`harmful`, `child_safety`, `harassment`, `spam`, `personal_info`, `other`; `child_safety`, "Puts a child at risk", was added in December 2026 for the video feed) and an optional note of up to 500 characters; reporting twice changes nothing. The web app is built (web only). The `content_reports` table exists (target, reporter, reason, status, time) but has **no `note` or saved-copy column yet**: add them with the report endpoint. There's no queue for Moderators to act on reports, and no auto-hide (Q15).

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 28 | **Read the feed:** As a member, I want to see a community's posts. | The community page's Posts section lists posts newest first: display name, how long ago, "Edited", the text, like and comment counts (the comment count opens the post). "Load more" gets 20 more and moves focus to the first new one. An empty feed says "No posts yet". Non-members see "Join to see posts" with **Join {community}**. | Built |
| 29 | **Read a post:** As a member, I want to open a post and its comments. | `/communities/{id}/posts/{postId}` shows the post and its comments, oldest first, with "Load more comments". Unknown or deleted: "This post isn't available". A link naming the wrong community moves to the right one. | Post: Built. Comments: Web only |
| 30 | **Create a post:** As a member, I want to start a conversation. | A text box with a "28 of 2,000 characters" counter and Post. Too long or empty is refused before sending. The post appears at the top at once, or with "waiting for a moderator… only you can see it". The house rules, personal-details and rate-limit messages appear when they apply. | Built (house rules step: Web only) |
| 31 | **Edit a post:** As the author, I want to fix a mistake. | Edit post in the ⋯ menu turns the post into the text box with Save and Cancel; "Edited" after saving. | Built |
| 32 | **Delete a post:** As the author, I want to remove what I wrote. | A confirmation, then it's gone from the feed and its page says "Your post was deleted". | Built |
| 33 | **Comment:** As a member, I want to reply to a post. | A text box under the comments (1,000-character counter). The comment appears at the end and the count goes up. Locked posts and posts awaiting review say why comments are closed. No replies. | Web only |
| 34 | **Edit or delete a comment:** As the author, I want to change or remove my comment. | Edit in place; confirmation before deleting; the count goes down. | Web only |
| 35 | **Like:** As a member, I want to show I appreciate a post or comment. | One tap likes, another unlikes. Both change at once and go back with a message if the call fails. | Web only |
| 36 | **Share:** As a member, I want to send a post to another member. | Share copies the link and says "Link copied". | Built (no API needed) |
| 37 | **Accept the house rules:** As a member, I want to know the rules before I post. | The first post, comment or like opens the house rules with **I agree** or **Not now**; agreeing saves and sends. If the rules change meanwhile, the new ones are shown. | Web only |
| 38 | **Report a post or comment:** As a member, I want to flag something harmful. | A reason (required) and an optional note; "Thank you for telling us". | Web only |
| 39 | **Block someone:** As a member, I want to stop seeing a person. | A confirmation ("You won't see each other's posts or comments anywhere"), then their posts and comments disappear. | Web only; "My blocks" not built |
| 40 | **Delete my account / export my data:** As a user, I want my posts handled properly. | See "Account deletion and data export". | Built (December 2026): export, and deletion with published posts kept as "Former member" |
| 41 | **Review before publishing:** As a Moderator, I want to check every post before others see it. | See "Review before publishing". | API built; screen not built |
| 42 | **Audit:** As an app owner, I want a record of every Admin and Moderator action. | Role changes, manual reconcile runs, and post approvals and rejections are recorded with who, what, to what and when, without personal details. | API built; no screen |

## API endpoints (all under `/api/v1`)

Member endpoints need the `CommunityMember` policy. A post or comment the caller can't see (unknown, deleted, someone else's awaiting review or rejected, a blocked person's, or in a community hidden from them) is `404`, so its existence isn't revealed. Hidden posts are checked before membership.

| Method | Path | Purpose | Status |
|--------|------|---------|--------|
| GET | `/communities/{id}/posts?cursor=` | Feed, newest first, 20 per page | Built |
| POST | `/communities/{id}/posts` | Create `{ body, confirmed? }`. Rate-limited | Built |
| GET / PUT / DELETE | `/posts/{postId}` | Read; edit own `{ body, confirmed? }`; delete own | Built |
| GET | `/posts/{postId}/comments?cursor=` | Comments, oldest first, 50 per page; each with `likeCount`, `isLiked` | Built |
| POST | `/posts/{postId}/comments` | Comment `{ body, confirmed? }` → `201`. Rate-limited | Built |
| PUT / DELETE | `/comments/{commentId}` | Edit or delete own comment | Built |
| PUT / DELETE | `/posts/{postId}/like` | Like or unlike; returns `{ postId, likeCount, isLiked }`. The per-person `likes` limit (120 an hour, shared by every like endpoint) | Built |
| PUT / DELETE | `/comments/{commentId}/like` | Like or unlike a comment; returns `{ commentId, likeCount, isLiked }`. Same limit | Built (`comment_likes`, migration `CommentLikes`) |
| POST | `/posts/{postId}/report` · `/comments/{commentId}/report` | Report `{ reason, note? }` → `204` | Built |
| POST | `/images` | Upload a picture (body = the file, `Content-Type` its type) | Built |
| POST | `/posts/{postId}/block-author` · `/comments/{commentId}/block-author` | Block the author | Not built (service built) |
| GET / DELETE | `/users/me/blocks` · `/users/me/blocks/{id}` | See and undo my blocks | Not built |
| GET | `/house-rules` | `{ version, text, publishedAt, acceptedByMe }` | Built |
| POST | `/house-rules/accept` | `{ version }`; `409 HouseRulesOutdated` if not current | Built |
| POST | `/auth/resend-verification` | Email the signed-in user a new verification link | Not built |
| GET | `/moderation/posts?cursor=` | Review queue (`ModeratorOnly`), oldest first, 20 per page | Built |
| POST | `/moderation/posts/{postId}/approve` | `{ submittedAt }`; returns `{ postId, status: "published" }` | Built |
| POST | `/moderation/posts/{postId}/reject` | `{ submittedAt, reason? }`; returns `{ postId, status: "rejected" }` | Built |
| GET | `/moderation/comments?cursor=` | Comment review queue | Built |
| POST | `/moderation/comments/{commentId}/approve` · `/reject` | As for posts; returns `{ commentId, status }` | Built |

- **A post:** `id`, `communityId`, `author { displayName }`, `body`, `createdAt`, `editedAt`, `likeCount`, `commentCount`, `isLiked`, `isMine`, `isPending`, `isLocked`, `isRejected`, `rejectionReason` (the writer only).
- **A comment:** `id`, `postId`, `author`, `body`, `createdAt`, `editedAt`, `likeCount`, `isLiked`, `isMine`, `isPending`.
- **A queue item:** `id`, `communityId`, `communityName`, `author`, `body`, `createdAt`, `editedAt`, `submittedAt`, `flaggedByScreening`.
- **No response contains user ids, emails, child details or who liked something.**

**Errors** are problem+json whose `title` is the code, in PascalCase (decided), with a fixed plain-language `detail`:
- `400` BodyEmpty, BodyTooLong, ReasonTooLong;
- `403` NotAMember (+ `communityId`), CommunityArchived, AccountSuspended, EmailUnverified, HouseRulesNotAccepted, NotAuthor, NotModerator, CannotBlockSelf, CannotReviewOwn;
- `404` CommunityNotFound, PostNotFound, CommentNotFound;
- `409` HouseRulesOutdated, PostLocked, PostAwaitingReview, PostRejected, NotAwaitingReview, ChangedDuringReview;
- `422` ContentBlocked, PersonalDetailsWarning (+ `personalDetails`);
- `429` RateLimited (+ `retryAfterSeconds` and `Retry-After`).

## Database (built)

- **posts:**
  - Content: `id`, `community_id`, `author_id`, `body` (≤ 2,000, check: not blank), `status` (`Published` / `Pending` / `Rejected`), `created_at`, `edited_at`, `deleted_at`, `locked_at`.
  - Counts: `like_count` and `comment_count` (check: ≥ 0).
  - Review: `submitted_at`, `flagged_by_screening`, `reviewed_at`, `reviewed_by_id`, `rejection_reason` (≤ 500).
  - `xmin` row version.
  - Indexes:
    - `ix_posts_feed` on (`community_id`, `created_at` desc, `id` desc) where not deleted;
    - `ix_posts_review_queue` on (`submitted_at`, `id`) where `Pending` and not deleted;
    - `ix_posts_deleted` for the purge.
- **post_comments:** `id`, `post_id`, `author_id`, `body` (≤ 1,000), `status`, `created_at`, `edited_at`, `deleted_at`, `image_count`, review (`submitted_at`, `flagged_by_screening`, `reviewed_at`, `reviewed_by_id`, `rejection_reason`), `xmin`. Posts also have `image_count` (0–4); text may be empty only when it is above 0.
- **content_images** (migration `PostPictures`): `id` (the stored picture's id), `uploader_id`, `post_id` or `comment_id` (never both), `position`, `width`, `height`, `thumbnail_width`, `thumbnail_height`, `bytes`, `created_at`, `attached_at`, `declared_at`, `removed_at` (stored copies gone).
- **post_likes:** primary key (`post_id`, `user_id`), `created_at`. Comment likes need a `comment_likes` table (not built).
- **house_rules** (`version`, `text`, `published_at`; version 1 seeded with six written rules in `Data/RulesSeed.cs`; version 2, December 24, 2026, migration `HouseRulesVersion2`, rewords rule 2 for pictures of children, so everyone accepts again before they next post or comment) and **house_rules_acceptances** (primary key `user_id`, `version`).
- **user_blocks:** primary key (`blocker_id`, `blocked_id`), `created_at`.
- **content_reports:** `id`, `target_type` (`Post` / `Comment`), `target_id`, `reporter_id` (null once the reporter's account is deleted), `reason`, `status` (`Open` / `Actioned` / `Dismissed`), `created_at`; an index on open reports. `note` and a saved copy of the text are still to add.
- **audit_log:** `id`, `actor_id` (set to null if the account is deleted, so entries outlive it), `action` (`user.roles.changed`, `cohorts.reconcile.run`, `post.approved`, `post.rejected`), `target_type`, `target_id`, `details` (jsonb: ids, role names and counts only), `created_at`; indexes on `created_at`, (`target_type`, `target_id`) and `actor_id`. Entries are saved in the same transaction as the action, except the manual reconcile run, whose entry is written after the run.

## Account deletion and data export (built, December 2026)

**Decided (December 2026): deletion happens at once, and published posts and comments stay as "Former member"** (Q16 below). Both live in `Api/Accounts/`: `AccountExportService` and `AccountDeletionService` (these replaced the planned `IPersonalDataProvider`).

- **`GET /users/me/export`:** `{ exportedAt, data: { … } }` with the person's own data only: account, profile, roles and country; children (nickname, birth month and year); communities joined; house-rules acceptances; posts and comments (with their own rejection reasons); video comments; pictures (short-lived links); videos with review results (decision, reason, kid-safe, date: never the reviewer's note or id); ids of what they liked; videos watched; reports they made (with their own note); people they blocked (by user id only); creator bio; sessions hosted and joined; Mentor applications (statement and status history, no references or reviewer notes); notifications. Never other people's text or names, or who viewed or liked their things. `Cache-Control: no-store`, saved as `the-village-my-data.json`; once an hour per person (`429`) (assumed, Sprint 5 Q17).
- **`DELETE /users/me { password }`:** checks the password (a wrong one is `400 PasswordIncorrect`, counted toward the usual lockout, `429 LockedOut`); refuses the system accounts (`403`) and anyone on the `Admin:Emails` list (`409 AdminListed`, since the Admin role would come back). Then, in this order:
  - removes every stored picture of theirs, and the pictures on posts and comments that are going (below). If the picture store is down nothing is deleted: `503 StorageUnavailable`, try again;
  - leaves every session they registered for, so waitlisted people move up;
  - in one transaction: lowers the like and view counts they added; deletes their comments and posts that aren't published (pending, rejected, deleted, or picture-only), with every comment on those posts; hands their published posts, comments and video comments to the **Former member** account (`FormerMember`, `f0e00000-0000-4000-8000-000000000001`, no password, locked) without pictures; cancels sessions they host that haven't ended, with a notice to everyone registered or waitlisted, and hands the rest to Former member; queues their videos' copies in `pending_provider_deletions`; writes the audit entry `user.deleted` (counts only); deletes the account, and with it (cascades) the profile, family and children, memberships, likes, views, blocks both ways, acceptances, notifications, Mentor applications, videos and sign-in tokens. Reports they made on posts and comments stay, without the reporter;
  - asks the video service to delete the copies; any that fail stay queued and the daily video cleanup retries them;
  - signs them out (`204`). Cookies elsewhere end within a minute (the security-stamp check), bearer tokens at once.
- **Former member:** shown as "Former member" wherever a name appears; can be reported but not blocked (`403 CannotBlockFormerMember`); can't reset a password.
- **Web:** Settings → "Your data": "Download my data" and "Delete my account" (says what goes and what stays, asks for the password); afterwards the landing page says "Your account has been deleted."
- **Not built:** a waiting period to change your mind, a confirmation email, and Admins deleting someone else's account.

## Pictures in posts and comments (decided December 2026; being built)

Every community role can add pictures: up to 4 on a post, 1 on a comment. Pictures of children are allowed with a declaration ("any child shown is my own or I have permission"), and every post or comment with a picture waits for a Moderator. The API and the web app are built.

- **Web (built):** the post and comment boxes have "Add photos" / "Add a photo" (`components/PhotoPicker`): each picture uploads at once with a progress bar and Remove (which cancels), files the API wouldn't take are named with the reason, and a checkbox with the declaration appears once a photo is chosen; posting is refused until it's ticked and every photo has finished. Editing changes the text only. Pictures show as a grid of thumbnails (`components/PostImages`); tapping one opens it full size with Previous/Next, Escape or Close. A link that has expired shows "Reload the page to try again". The Review page has two queues, Posts and Comments, each showing the pictures. A rejected comment shows "Not approved" and the reason to its writer. Adding a photo before accepting the current house rules opens the rules first; after "I agree" the photo uploads, and "Not now" leaves it marked "Agree to the house rules to add photos."

- **Upload first (built):** `POST /images`, the body is the file itself with its type as `Content-Type` (not a form, so another site can't send one without the CORS check). Only someone who could post (verified, not suspended, house rules accepted; a community role). `201 { id, width, height, url, thumbnailUrl, expiresAt }`. Errors: `415 TypeNotAllowed`, `400 ImageEmpty` / `NotAnImage`, `413 ImageTooLarge` / `TooManyPixels`, `503 StoreUnavailable`, `429 RateLimited` (`RateLimits:ImageUploadsPerHour`, 30, counted from `content_images`). A picture not used by a post or comment within a day is removed by the daily purge.
- **Attach (built):** create a post or comment with `imageIds` (in order; 4 on a post, 1 on a comment, else `400 TooManyImages`) and `childDeclaration: true` (else `400 ImagesNotDeclared`). Only your own unused uploads, each once (else `400 ImageNotAvailable`, and nothing is saved). Text is optional when there are pictures. Editing changes the text only; pictures stay. The declaration time is kept on each picture (`declared_at`).
- **Review (built):** a post or comment with pictures is `Pending` until a Moderator approves it, whatever `Posting:ReviewAllPosts` says. Comments now have the same review as posts: `GET /moderation/comments` (oldest first, with the post's text for context and the pictures), `POST /moderation/comments/{id}/approve|reject { submittedAt, reason? }`, the same `409 ChangedDuringReview` / `NotAwaitingReview` and `403 CannotReviewOwn`, audit `comment.approved` / `comment.rejected`. Approving adds it to the post's comment count. A rejected comment is shown only to its writer, with `isRejected` and `rejectionReason`. Comments screening held before this was built were put in the queue by the migration.
- **Shown (built):** posts, comments and both queues carry `images: [{ id, width, height, url, thumbnailUrl, expiresAt }]`, with fresh links each time.
- **Reports (built):** `POST /posts/{id}/report` and `/comments/{id}/report { reason, note? }` → `204`, for anyone who can see it, not their own (`403 CannotReportOwn`); reasons as for videos (`400 ReportReasonInvalid`), note up to 500 characters (`400 NoteTooLong`); reporting twice changes nothing. **Not built:** a Moderator screen for post and comment reports.
- **House rules version 2 (built):** rule 2 now reads: "Keep children safe and private. Share a picture of a child only if they're your own or you have their parent's permission, and tick the box that says so; a moderator checks every picture before anyone else sees it. Never share a child's full name, school, address or anything else that shows who they are or where to find them, in words or in a picture (a school badge, a street sign, a house number)." The other rules are unchanged; version 1 is kept as published.
- **Deleting (built):** deleting a post or comment removes its pictures (a post's include its comments') at once, unless it or its post has an open report; then the purge removes them with the row, 30 days later and once no report is open.

- **What is taken (built):** JPEG, PNG and WebP up to 10 MB (`Images:MaxBytes`) and 40 million pixels (`Images:MaxPixels`, checked from the file's header before it is decoded). The file's real content decides its type, not its name or the type the browser sent. GIF, SVG and HEIC are refused (HEIC can't be decoded on the Linux server; phones hand browsers a JPEG).
- **Cleaned (built):** every picture is turned upright from the camera's orientation tag and re-encoded as JPEG, which drops every hidden detail (location, camera, date). See-through parts become white. Two copies are kept: at most 2048 px on the longer side (`Images:MaxSide`) and a thumbnail at most 400 px (`Images:ThumbnailSide`). The original is never stored.
- **Stored privately (built):** `IImageStore`, chosen by `Images:Store`: `Azure` (a private Blob Storage container, `Images:Container`, reached with the app's managed identity at `Images:BlobServiceUri`, or a connection string from the env var `Images__ConnectionString` for Azurite), `Local` (a folder, `Images:LocalPath`, default `App_Data/images`, for development) or `Fake` (tests). Keys are the picture's id (32 hex characters) and `{id}-thumb`; nothing else is accepted.
- **Shown through short-lived links (built):** links last `Images:LinkMinutes` (15) and allow reading one picture only: an Azure user delegation SAS (`sp=r`, https only), or for the Local store `GET /api/v1/image-files/{token}`, a token protected with the app's Data Protection keys that names the picture and its expiry. A changed, made-up or expired token, or a deleted picture, is the same `404`. Links are made fresh whenever a picture is shown; they are never stored.

## Planned (agreed, not built)

Registration never asks for an invite code (decided: invite codes were dropped).

- **Community Team posts:**
  - One "Community Team" system account that can't sign in owns them (decided). Members never learn which Admin wrote one; the audit log records the Admin.
  - They're published at once, labelled `isTeam: true` with a "Community Team" badge, and can be reported but not blocked.
  - An Admin endpoint publishes one in any active community.
- **Starter posts:** `dotnet run --project Api -- seed-starter-posts` adds three Community Team posts to each Topic community (a welcome, a tip prompt and a house-rules reminder). Running it again adds nothing, except that starter posts still holding the old `[PLACEHOLDER]` drafts get the written text, unless someone edited or deleted them.
- **Screens:**
  - `/moderation` (Moderators and Admins): the review queue with Approve and Reject.
  - `/admin` (Admins): "Post as Community Team".
  - Writers see "Awaiting review" or "Not approved".
- **Notification bell (decided, minimal):** "someone commented on your post", not for your own comments or between people who've blocked each other. Unread count in the header; opening one opens the post. No email, push or settings (those wait for Sprint 2B/3B).
- **The remaining member endpoints** in the table above, then a live check of the posting pages against the real API.

## Questions for you

1. ~~Unverified emails~~ Decided (December 2026): the verified-email rule applies only while `Auth:RequireEmailVerification` is on; with it off, unverified accounts can post, comment and like.
2. ~~Length limits~~ Decided: posts 1–2,000, comments 1–1,000.
3. **Links:** currently plain text and not clickable. Should they become clickable, opening outside the app with a warning?
4. ~~Reading~~ Decided: reading needs only membership.
5. **After leaving:** posts stay, and the person can't see, edit or delete them again unless they rejoin. Right?
6. **House rules:** who writes the text, and who publishes a new version (Admins only)? No publish endpoint exists yet.
7. **Role labels:** currently display name only. Show "Mentor" or "Specialist" next to those authors' names?
8. ~~Deleted content~~ Decided: removed 30 days after deletion unless reported.
9. ~~Rate limits~~ Decided: 5 posts, 30 comments, 120 likes an hour.
10. ~~Liking comments~~ Decided: comments can be liked.
11. **Share for non-members:** currently "Join this community to view this post", naming the community. That confirms a post exists there. Acceptable, or show a plain "not found"?
12. ~~Notifications~~ Decided: a minimal comment bell (see "Planned").
13. ~~Counts~~ Built: stored on the row and updated atomically.
14. **Sprint 3B:** reporting, screening and blocking basics are built as above. The moderation console waits for your Sprint 2B/3B spec; account deletion and export are built ("Account deletion and data export").
15. **Auto-hide:** hide a post or comment automatically after 3 reports from different people, until a Moderator decides?
16. **Account deletion:** delete the person's posts (with everyone's comments on them), or keep them as "Former member"? **Answered (December 2026): keep published posts and comments as "Former member"; the rest is deleted.**
17. **Moderators reading:** must Moderators be members to read a community's posts outside the review queue? Assumed: they see posts only through the queue (and later, reports).
18. **Monthly privacy:** in a Monthly community a display name appears next to a child's age group. Acceptable, or show initials there?
19. **Flagged comments:** screening still holds flagged comments, but you decided comments never wait and nothing can approve them. Publish them at once (a) marked for Moderators to look at later, or (b) unmarked? **Overtaken (December 2026):** comments with pictures needed a review queue, so flagged comments now wait in it too (`/moderation/comments`). Say if you'd rather publish flagged comments at once.
20. **Rejected posts:** keep them indefinitely (now), or remove them like deleted posts after 30 days?
21. **Small choices made without asking (assumed):**
    - the five report reasons, and a 500-character note;
    - "Village member" for people with no display name;
    - comment paging with `?cursor=`, the same as the feed;
    - Admins review posts as well as Moderators.

# SPEC: Sprint 5: Parent Video Platform (partly built; being re-specified)

Scope (from `mvp.md`): **Frontend:** Video Feed, Video Player, Video Upload. **App tier:** Video Moderation Workflow, Publishing Workflow. **Backend:** Video Service, Blob Storage Integration. **Deliverables:** Watch Videos, Upload Videos, Creator Profiles.

**This section covers:** uploading, reviewing, publishing, watching and removing videos; creator profiles; the home page swipe feed; how reporting, blocking, comments and likes apply to videos; and account deletion and export. The rules below were set in December 2026 and replace the earlier guesses (old questions 1–5). The swipe feed overlaps with Sprint 9 (Home Feed Assembly) in `mvp.md`: this sprint builds a video-only feed, and Sprint 9 can fold it into the full home feed.

**Status, December 2026.** Built, to the earlier rules: the provider, signed upload (up to 200 MB), statuses, the processing callback, thumbnails, review, the web upload screen, and the playback endpoint. "What changes in the built code", below, lists what these rules change. Not built: everything else. Answers given in review are marked **(decided)**; guesses waiting for an answer are marked **(assumed, Qn)** and listed at the end.

## Rules (decided)

### Who can upload

- **Every community role can upload (decided December 2026):** Parents, Mentors, Specialists, Moderators and Admins (`VideoRules.UploaderRoles`; the web's `canUploadVideos` matches). Everyone sees **Upload video** in the menu. Every video still waits for a Moderator or Admin before anyone else sees it, and reviewers never review their own. Anyone without a community role (a Mentor or Specialist waiting for approval) gets `403`.
- **The account must be ready:** a verified email (`403 EmailUnverified`), not suspended, and the current house rules accepted (as Sprint 4, rule 6). **Not built yet:** the 24-hour account age (`403 AccountTooNew`).
- **Mentor and Specialist** here means the approved role: someone still waiting for approval has no community role yet, so they can't upload.

### Limits

- **Built today:** one limit for everyone, `RateLimits:VideoUploadsPerDay` (5). **Planned:** Parents 3, Mentors and Specialists 10 (Admins 10, assumed Q1). Someone with several roles gets the highest. Counted over the last 24 hours from every upload started, including failed and deleted ones (assumed, Q2), under a per-user lock as now; `429 RateLimited` with `Retry-After`. Settings `RateLimits:VideoUploadsPerDayParent` (3) and `RateLimits:VideoUploadsPerDayCreator` (10).
- **Length:** at most 6 minutes (`Video:MaxDurationSeconds` = 360), enforced by Cloudflare (`maxDurationSeconds`). Longer fails with `VideoTooLong`.
- **Size:** more than 0 bytes and at most 1 GB (`Video:MaxSizeBytes` = 1,073,741,824).
- **File types:** MP4, MOV and WebM, as now (assumed, Q3).
- **Title and description:** as now (1–100 and up to 1,000 characters, cleaned and screened like posts).

### Uploading over 200 MB: resumable uploads (decided by the 1 GB limit)

**As built (Bunny Stream, which replaced Cloudflare, Dec 2026):** `POST /videos/uploads` creates the video at Bunny and returns Bunny's tus endpoint as `uploadUrl`, with `protocol: "tus"` and the signed `uploadHeaders` (`AuthorizationSignature`, `AuthorizationExpire`, `VideoId`, `LibraryId`). The web sends the file with `tus-js-client` in 50 MB parts and, after a dropped connection, carries on from what arrived (within the visit; nothing is kept after a reload). It never sends the file name or title: the metadata is the type and our video id. In Development the Fake provider's `uploadUrl` is the API's own stand-in, `/api/v1/dev/tusupload` (`Video:FakeUploadUrl`), so a real browser upload works on a laptop. The plan below was written for Cloudflare.

Cloudflare's one-step browser upload takes at most 200 MB. Anything larger must use its resumable upload (the tus protocol), so every upload uses it, whatever the size:
- **The API** asks Cloudflare for a one-time upload address: `POST /accounts/{id}/stream?direct_user=true` with `Tus-Resumable: 1.0.0`, `Upload-Length` (the declared size) and `Upload-Metadata` (`maxDurationSeconds`, `expiry`, `requiresignedurls`, `allowedorigins`). The address comes back in the `Location` header and the video id in the `stream-media-id` header (Cloudflare says not to read the id from the address). The file still never passes through our API.
- **The browser** sends the file in 50 MB pieces (52,428,800 bytes: Cloudflare needs at least 5 MB, a multiple of 256 KB, the same size throughout, and at most 200 MB). After a dropped connection it asks Cloudflare how much arrived and carries on from there, so a parent on a phone doesn't start again. The web app uses `tus-js-client` (a new dependency) for this.
- **Unknown from Cloudflare's docs, checked when built:** whether Cloudflare refuses a file larger than `Upload-Length`, and how long the address lasts by default. We send `expiry` (1 hour, `Video:UploadLinkMinutes`), and the processing callback checks the final size against the limit, as now.
- **The local stand-in** takes the same pieces at its development address, so the browser code is the same in development and tests.

### Every video is reviewed

- **No one but the uploader sees a video until a Moderator or Admin approves it**, whatever the community or post-review setting (replaces old question 6). Reviewers never review their own videos.
- Approved videos are `Published`; rejected ones stay visible to the uploader only, with the reason.

### The declaration

The upload form has two checkboxes; both are required (`400 DeclarationNotConfirmed`):
1. "I have the right to share everything shown and heard in this video."
2. "Any child shown is my own, or I have their parent's permission."

The API stores `declaration_version` and `declared_at` with the video, so the wording can change later and we still know what each uploader agreed to. Reviewers see that the declaration was made; they can't check it, and a video that breaks it is rejected or, once published, removed after a report (replaces old question 2).

### Kid-safe

- **A yes/no flag on each video, set only by an Admin, when approving it** (`kidSafe: true` on approve; a Moderator sending it gets `403 KidSafeAdminOnly` and nothing changes). It starts off. The uploader can't set it or ask for it (assumed, Q4). It's recorded on the review row and in the approval's audit entry (`{ kidSafe }`).
- Only Admins see it (`isKidSafe` is `null` for everyone else). Changing it after approval isn't built yet (open: a separate set/clear endpoint, Q4).
- **Nothing uses it in Sprint 5** except showing a "Kid-safe" label to Admins. It's meant for the Kids Zone (Sprint 10), which may show only kid-safe videos.

### Each video belongs to one community

- **The uploader picks one community they've joined**, Monthly or Topic (`400 CommunityRequired`; `403 NotAMember` if they haven't joined it). It can't be moved later (assumed, Q5).
- **Only members of that community can watch it** (assumed, Q6), and the uploader always can. Moderators and Admins can watch any video they review, and any reported video.
- **Leaving the community** stops someone watching its videos but doesn't remove their own uploads. An **archived** community's videos are hidden like its posts (`404`), and come back if it's restored.
- **Monthly communities:** a video stays in the Monthly community it was posted to; children moving to the next month's group don't take it with them (assumed, Q7).

### Videos never leave the app

- **Only signed-in members can play a video**, through short-lived signed addresses (`requiresignedurls`; 1 hour, never cached, never logged). Thumbnails are signed the same way.
- **No downloads:** tokens never carry Cloudflare's `downloadable` claim, and downloads are never turned on for a video.
- **No public, embed or share links:** Cloudflare's own player and embed codes aren't used. "Share" copies an in-app link (`/videos/{id}`), as for posts in Sprint 4; opening it needs a signed-in member of the community. Pages about videos carry no preview tags (Open Graph) that would show a title or thumbnail in other apps.
- **Allowed origins:** each video is uploaded with `allowedorigins` set to the web app's own domains (from `Cors:AllowedOrigins`), so Cloudflare refuses manifests and video pieces requested from other sites. Cloudflare's docs don't say whether this also covers thumbnails, or how it works with the future mobile app (assumed, Q8).
- **What we can't stop:** someone filming their screen. The house rules forbid sharing videos outside The Village (assumed, Q9).

## What changes in the built code

| Built | Changes to |
|-------|-----------|
| Mentors, Specialists and Admins upload (`NotACreator`) | Parents, Mentors, Specialists and Admins; accounts over 24 hours old (`NotAllowedToUpload`, `AccountTooNew`) |
| 5 uploads a day for everyone | 3 for Parents, 10 for Mentors and Specialists |
| 10 minutes, 200 MB, one-step upload | 6 minutes, 1 GB, resumable (tus) upload in pieces, in the API, the local stand-in and the web app |
| One `confirmedRights` checkbox | Two checkboxes, stored with a declaration version |
| Videos belong to the whole app | `community_id` on every video, chosen at upload; watching needs membership |
| No kid-safe flag | `kid_safe`, Admins only |
| No allowed origins | `allowedorigins` set at upload |
| Playback: anyone signed in sees published videos | Members of the video's community only |

Videos uploaded before the change have no community. They're development data only (nothing is in production), so the migration deletes them rather than guessing a community (assumed, Q10).

## The video service (decided)

- **Cloudflare Stream** stores, encodes and streams the videos, and makes the thumbnails (see `DECISIONS.md`, 7). The browser uploads straight to Cloudflare, so video files never pass through our API.
- **`IVideoProvider`** (in `api/Api/Videos/`) is the only code that talks to the provider. Swapping providers means writing a new implementation, not changing the rest of the app. It does four things:
  - **Create an upload:** returns a one-time resumable upload address, the provider's video id and when the address expires. The size, length, signed-playback and allowed-origins settings are set on the provider's side as well as ours.
  - **Playback:** a signed playback address that expires (see "Watching").
  - **Get a video's state:** used when the browser says the upload finished.
  - **Check and read a callback:** checks the signature and turns the provider's message into our own `ProcessingResult` (provider id, ready or failed, length, size, failure code).
  - **Thumbnail and delete:** builds a thumbnail address; deletes a video on the provider.
- **Two implementations:** `CloudflareStreamProvider`, and `LocalVideoProvider` for development and tests. The local one gives a signed local upload address, keeps files in a temporary folder, sends its own signed "processing finished" callback `Video:Local:AutoProcessSeconds` (3) after a file arrives (tests set -1 and send it themselves), and serves a placeholder thumbnail. Its upload and thumbnail endpoints (`/api/v1/dev/…`) exist only in Development. It keeps pending uploads in memory, so an upload address given out before an API restart stops working. `Video:Provider` picks one (`Cloudflare` or `Local`); development defaults to `Local`.
- **Settings:** `Video:Cloudflare:AccountId`, `ApiToken`, `WebhookSecret`, `CustomerCode` (the `<CODE>` in `customer-<CODE>.cloudflarestream.com`), `SigningKeyId` and `SigningKey` (the signing key's `pem` exactly as Cloudflare returns it, base64). With `Video:Provider=Cloudflare` the API won't start unless all six are set; the error names the missing settings, never their values. Secrets come only from environment variables (`Video__Cloudflare__ApiToken` and so on), never appsettings. `.env.example` lists them with empty values.

## Statuses

You named five statuses. Two more are needed (assumed, Q5): one before the file arrives, and one for when processing fails.

| Status | Meaning | Who sees it |
|--------|---------|-------------|
| `AwaitingUpload` | The upload address was given; the file hasn't arrived. | The uploader |
| `Uploaded` | Cloudflare has the whole file. | The uploader |
| `Processing` | Cloudflare is encoding it. | The uploader |
| `PendingReview` | Ready to play, waiting for a Moderator. | The uploader and Moderators |
| `Published` | Approved: members can watch it. | Every community role |
| `Rejected` | A Moderator said no, with an optional reason. | The uploader |
| `Failed` | Cloudflare couldn't use the file (not a video, too long, too large, damaged) or the address expired unused. | The uploader |

**Moves (pure rules in `VideoRules`, unit-tested):**
- `AwaitingUpload` → `Uploaded` when the browser says the upload finished and Cloudflare confirms it has the file.
- `Uploaded` → `Processing` when Cloudflare reports it's encoding. Usually this happens straight away, so the web app may never show `Uploaded`.
- `AwaitingUpload`, `Uploaded` or `Processing` → `PendingReview` when the "ready" callback arrives. This can happen before the browser reports anything.
- `AwaitingUpload`, `Uploaded` or `Processing` → `Failed` on an "error" callback, or when the daily job finds the upload address expired unused.
- `PendingReview` → `Published` or `Rejected` by a Moderator, as with posts: the decision names the `submittedAt` it saw, your own video is `403 CannotReviewOwn`, and the reason is at most 500 characters.
- Nothing leaves `Published`, `Rejected` or `Failed` except deletion. Re-uploading means a new video.
- **Every video is reviewed before anyone else sees it (decided),** whatever `Posting:ReviewAllPosts` says.

## The processing-finished callback

- **The endpoint:** Cloudflare calls `POST /api/v1/webhooks/video` when a video is ready or has failed. It needs no sign-in; the signature is the check.
- **The signature:**
  - The `Webhook-Signature` header is `time=<unix seconds>,sig1=<hex>`. `sig1` must equal the HMAC-SHA256 of `"{time}.{raw body}"` with `Video:Cloudflare:WebhookSecret`, compared in constant time.
  - The time must be within 5 minutes of now (our choice: Cloudflare only says to refuse times "too old for your application").
  - Otherwise: `401`, nothing changes, and the log says "invalid video callback signature", without the body.
- **Repeats change nothing:**
  - Cloudflare's docs don't say whether it retries or repeats callbacks, so we assume it may send the same one more than once, or late. The video is found by its provider id, which is unique in the table.
  - The change happens only if the rules allow that move from the current status. A "ready" callback for a video already `PendingReview`, `Published`, `Rejected` or `Failed` is answered `200` and does nothing.
  - The update is one statement guarded by the status it was decided from (`WHERE status = <the status read>`), so two copies of the callback arriving together can't both act; the loser re-reads and finds nothing left to do. The audit entry is written in the same transaction, so there's one per change.
  - An unknown provider id, a deleted video, and a signed body we can't use (another state, or not a callback) are answered `200` and ignored, so Cloudflare stops sending them. Unknown ids are logged with the provider id only.
  - A body over 64 KB is `413`.
- **Setting it up (once per Cloudflare account):** `PUT https://api.cloudflare.com/client/v4/accounts/<ACCOUNT_ID>/stream/webhook` with `{"notificationUrl":"https://<api host>/api/v1/webhooks/video"}`; the answer's `secret` is `Video:Cloudflare:WebhookSecret`. Cloudflare won't call localhost, so testing against real Cloudflare locally needs a tunnel.
- **Stored from the callback:** length, size, the thumbnail time, and a failure code. Cloudflare's docs name the error field both `status.errorReasonCode` and `status.errReasonCode`, so both are read. Its codes map to ours: `ERR_DURATION_EXCEED_CONSTRAINT` → `VideoTooLong`; `ERR_NON_VIDEO` → `NotAVideo`; everything else (`ERR_MALFORMED_VIDEO`, `ERR_DURATION_TOO_SHORT`, `ERR_UNKNOWN`, new codes) → `ProcessingFailed`. `VideoTooLarge` comes from our own check of the reported size (Cloudflare refuses files over 200 MB at upload, with no error code). A length or size of `-1` means unknown. Cloudflare's own error text is never shown or stored.
- **When the browser checks in** (`/videos/{id}/uploaded`), Cloudflare's state moves the video to `Uploaded` (`queued`, `downloading`) or `Processing` (`inprogress`). A `ready` or `error` state seen there also counts as `Processing`: the callback, which carries the length and reason, makes the final move.
- **Audit:** `video.processed` (ready or failed, with the provider id), `video.approved`, `video.rejected` and `video.deleted`, never the title or description.

## Thumbnails

- **Cloudflare makes the thumbnail.** We store the moment to take it from: 1 second in, or the middle for videos shorter than 2 seconds, sent as whole seconds (`time=1s`; Cloudflare's docs show no fractions, so the middle of a 1-second video is `0s`). The address is `https://customer-<CODE>.cloudflarestream.com/<token>/thumbnails/thumbnail.jpg?time=1s&height=360`: for a signed video the token takes the place of the video id. No image files are stored by us.
- **Videos need signed addresses** (`requireSignedURLs`), so only signed-in members can watch them or see the thumbnails. The API signs a short-lived token (an RS256 JWT with `sub` = video id and `kid`, valid 1 hour; Cloudflare allows at most 24) with the Stream signing key, locally, without calling Cloudflare.
- **`thumbnailUrl`** is `null` until the video is ready. Before then the web app shows a plain placeholder.

## User stories

"Built, to change" means built to the earlier rules; "What changes in the built code" says how. Reporting, comments and likes on videos are in "Reporting, blocking, comments and likes".

### Uploading

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 43 | **Upload a video:** As a parent, Mentor or Specialist, I want to share a video with a community I've joined. | `/studio/upload` in Creator Studio (`/videos/upload` redirects there; a "Creator Studio" link in the header for anyone who can upload): pick a file, a title, an optional description, and **a community** from the ones I've joined, and tick **both declarations**. The wrong type or size is refused before anything is sent, saying which types and how big (up to 1 GB, 6 minutes). Then "Uploading… 45%" with a progress bar, which screen readers hear in 10% steps, and Cancel. | Built at `/videos/upload` with the community (only ones I've joined; a community's page links "Upload a video" with it chosen); still to change: Creator Studio, two declarations, 1 GB |
| 44 | **Keep going after a dropped connection:** As a parent on a phone, I don't want to start a large upload again. | If the connection drops, the page says "Connection lost. We'll carry on when you're back online." and carries on from where it stopped, without me doing anything, while the page stays open. Cancel stops it for good. | Not built |
| 45 | **Know when I can upload:** As a new or unverified member, I want to know why I can't upload yet. | Instead of the form: "Verify your email address to upload videos." with a link to send it again; "You can upload videos from {date and time}." for accounts under 24 hours old; "You can upload 3 videos a day. Try again in 3 hours." (10 for Mentors and Specialists); "Join a community to upload videos." with a link to Communities. Moderators don't see the Upload link. | Not built (the API refuses; the page doesn't explain) |
| 46 | **Follow my upload:** As an uploader, I want to know what's happening. | After the upload: "Processing your video. This can take a few minutes." The page checks every 5 seconds, then shows the thumbnail, "Waiting for a moderator. Only you can see it." and **Watch your video**. | Built (without the Watch link) |
| 47 | **Understand a failure:** As an uploader, I want to know what went wrong and what to do. | Plain messages, each with **Try again**: lost connection that didn't come back, not a video, too long ("Videos can be up to 6 minutes."), too large ("Videos can be up to 1 GB."), address expired, daily limit, service unavailable, personal details in the title ("Upload anyway"). Nothing technical shown. | Built, to change (the limits in the messages) |
| 48 | **My videos:** As an uploader, I want to see my uploads and their status. | `/studio` (Creator Studio's first tab): my videos, newest first, with a thumbnail, title, community name and a plain status ("Processing", "Waiting for a moderator", "Published", "Not approved: {reason}", "Didn't upload: {why}"). Each opens the video; each has Edit (title and description, screened again) and Delete (story 58). | Being built (see "Web pages on the API") |

### Reviewing and publishing

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 49 | **Review a video:** As a Moderator or Admin, I want to check every video before anyone else sees it. | `/moderation` gets a Videos tab, oldest first: the player, thumbnail, title, description, uploader's display name and role, the community, length, "Declaration made {date}", and `flaggedByScreening`. **Approve** or **Reject** (optional reason, up to 500 characters). My own videos aren't in my list. If someone else decided first: "Someone else has already reviewed this video." | API only, to change (community, declaration, player) |
| 50 | **Published:** As an uploader, I want my video to reach my community once approved. | Approving publishes it at once: it appears in the community's Videos, in members' feeds and on my creator profile. My videos shows "Published"; a rejected one shows the reason. The bell says "Your video is now published." or "There's an update on a video you uploaded." | Being built (the bell, see "Web pages on the API") |
| 51 | **Mark a video kid-safe:** As an Admin, I want to mark videos suitable for children. | On a published video, Admins see **Mark kid-safe** / **Remove kid-safe**, and a "Kid-safe" label once set. No one else sees the button or the label. Recorded in the audit log. | Not built |

### Watching

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 52 | **Watch a video:** As a member, I want to watch a video, even on a slow phone connection. | `/videos/:id`: the player (thumbnail as poster, standard controls, plays inline on phones), title, the uploader's display name linking to their creator profile, the community name linking to it, how long ago, length, description. Quality follows the connection; an expired address is renewed without me noticing. A video in a community I haven't joined: "Join {community} to watch" with **Join**, and nothing else about the video; after joining, the video loads in place. Anything else I can't watch: "This video isn't available." | Built on the web, December 2026 (`pages/VideoPage.tsx`), except the creator link (`/creators/:id` not built) and liking, editing or deleting comments |
| 53 | **Captions:** As a viewer, I want captions; as an uploader, I want to add them. | Viewers pick captions in the player. On my own video I see Captions: the languages added, **Add captions** (a language and a `.vtt` file, with plain messages for the wrong type or size) and **Remove**. | Not built |
| 54 | **A community's videos:** As a member, I want to see the videos in a community I've joined. | The community page gets a Videos section beside Posts: published videos, newest first, as thumbnails with title, creator and length; "Load more" gets 20 more. Non-members see "Join to see videos". Empty: "No videos yet". | Not built |
| 55 | **Swipe through videos on the home page:** As a parent, I want to watch videos from my communities without looking for them. | `/home` **is** the Videos feed (decided December 2026; the Family Dashboard moved to `/dashboard`): published videos from every community I've joined, one at a time, filling the screen on phones. Swipe up or down, scroll, the mouse wheel, the arrow keys, or **Next** / **Previous** buttons (always there for keyboards and screen readers) to move. A video starts muted when it's mostly in view and pauses when it leaves; tap to pause or play; the speaker unmutes. See "The swipe feed (web)". It doesn't start by itself when I've asked for less motion or my browser asks to save data: it waits for Play. My own videos and blocked members' videos aren't shown. At the end: "You're all caught up" with a link to Communities. No communities joined: "Join a community to see videos". | Not built |

### Creators

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 56 | **See who made a video:** As a member, I want to see more from a creator I like. | `/creators/:id` (from the name on any video): display name, picture, short bio, role ("Parent", "Mentor", "Specialist"), and their published videos that I can watch (only in communities I've joined), newest first. Nothing else: no email, name, children, communities list or anything they haven't published. A blocked member's profile: "This profile isn't available." | Not built |
| 57 | **My creator profile:** As an uploader, I want to see what others see. | My own profile shows the same, plus a link to My videos. I write a short creator bio (up to 200 characters) for it; the picture comes from my existing profile. (Changed December 2026: the bio is the creator profile's own, screened, not the account bio.) | Not built |

#### Creator profiles and My videos (decided, being built)

- **A creator profile** (`creator_profiles`): the user id, a **bio of 1–200 characters**, and when it was created and last changed. Anyone allowed to upload videos (today Mentor, Specialist or Admin) can write one with `PUT /me/creator-profile { bio, confirmed? }`.
  - The bio is **screened by `IContentScreeningService`** like comments. Blocked words: `422 ContentBlocked`. Personal details: `422 PersonalDetailsWarning` until resent with `confirmed: true`.
  - Text that screening only flags is saved, but **only the creator sees it**, marked "waiting for review" (`bioStatus: pending`). Everyone else sees no bio until it's changed. A moderator review screen for bios isn't in this pass.
  - Sending an empty bio clears it. Others: `403 NotACreator`. The bio is never logged.
- **`GET /creators/{id}`** (any signed-in member) returns, and nothing else:
  - the display name;
  - the bio (if published);
  - when the profile was created;
  - the creator's **`Published` videos in communities the viewer has joined**, newest first, 20 a page (`?cursor=`). Each video gets the same card fields as a community's videos.

  It never includes an email, first or last name, phone, date of birth, children, families or the list of communities. A person who has blocked the viewer, or whom the viewer has blocked, or who isn't a creator (no profile and no published video): `404 ProfileNotFound`, "This profile isn't available." The creator viewing their own profile sees the same, plus `bioStatus`.
- **`GET /me/videos`** (the uploader): **every one of their videos, in every status**, newest first, 20 a page. Each has:
  - the status;
  - the **review result** (`approved` / `rejected`, when, and for rejections the reason code and the reviewer's note to the uploader);
  - removals (reason) and failures (`failureCode`).

  `GET /videos/mine` stays as another name for it. Deleted videos aren't listed.

### Removing

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 58 | **Remove my video:** As an uploader, I want to take my video down. | **Delete** on my video and in My videos asks "Delete this video? This can't be undone." It disappears for everyone at once, from feeds, profiles, links and the review queue; Cloudflare's copy is removed. | API built; screen not built |
| 59 | **Remove someone's video:** As a Moderator or Admin, I want to take down a published video that breaks the rules. | **Remove** on any published video, with a required reason. It disappears for everyone at once; the uploader sees "Removed by a moderator: {reason}" in My videos. Recorded in the audit log. | Not built |
| 60 | **Share inside the app:** As a member, I want to send a video to another member. | **Share** offers the in-app link (`/videos/{id}`): on a phone through the phone's share sheet, elsewhere by copying it ("Link copied. Only members of {community} can watch it."). The link carries nothing but the id; no preview for other sites. | Being built |

### Web pages on the API (decided December 2026, being built)

Every video screen in the web app runs on the real API through `@village/client`: the home feed and its player, `/videos/:id`, `/creators/:id`, Creator Studio and the bell. Stubs stay for tests only.

**Loading and errors, on every screen:**
- While loading: a skeleton in the shape of what's coming (`components/Skeleton`), never a blank page. Each part loads and fails on its own (the video and its comments, a profile and its videos).
- A failure shows one plain message with **Try again**; nothing technical. The words come from one table in `@village/client/lib/errors`, so the web and phone apps say the same thing:

| Error | Message | Action |
|---|---|---|
| `429 RateLimited` (`retryAfterSeconds`) | "You've done that a lot in a short time. You can try again in about {n} minutes." (comments, likes); uploads keep "You can upload {n} videos a day. Try again in {n} hours." | The button is disabled until then; the time counts down |
| `403 AccountSuspended` | "Your account is suspended, so you can't {post, comment, upload} right now." | None; reading still works |
| `403 NotAMember` (`communityId`, `communityName`) | "Join {community} to watch." (videos) or "Join {community} to {comment, like}." | **Join**, then the action is retried |
| `403 EmailUnverified` | "Verify your email address to {comment, upload}." | **Send the link again** |
| `403 HouseRulesNotAccepted` | "Please read and accept the house rules first." | **Read the house rules** |
| `404` (`VideoNotFound`, `ProfileNotFound`, `CommentNotFound`) | "This video isn't available." / "This profile isn't available." / "This comment was removed." | Back |
| `502`, network | "We can't reach The Village right now." | **Try again** |
| `401` | Signs out and goes to sign-in, then back to the same page | |

**`/videos/:id` (story 52):**
- On a phone, the player fills the width (16:9, or 9:16 capped at 70% of the screen height), plays inline, and the details and comments follow below; on a wide screen, comments sit beside the player.
- Shown: title, the uploader's display name (links to `/creators/:id`), the community (links to it), how long ago, length, view count, description, **Like** with its count, **Share** (story 60), **Report**, and the uploader's **Edit** / **Delete** on their own video.
- A view is recorded once the video has played for 3 seconds (`POST /videos/{id}/view`).
- Comments: oldest first, 50 at a time with **Show more**; a box to comment (1–1,000 characters, the same screening messages as post comments); like, edit and delete your own.
- Non-member: only "Join {community} to watch" and **Join**. After joining, the page loads the video without a reload.
- **Built (December 2026):** `pages/VideoPage.tsx` with `components/VideoPagePlayer.tsx` and the shared `CommentThread`; `GET /videos/{id}` now also returns `communityName`. Comments sit below the player on every screen size for now, and the uploader's name isn't a link until `/creators/:id` exists. Admins and moderators can see any published video, so they never get the Join screen.

**`/creators/:id` (stories 56–57):**
- The display name, picture, role and the bio (if published), then a **grid** of published videos the viewer can watch: 2 columns on a phone, 3–4 on wider screens, each card a thumbnail with title, length and community, linking to `/videos/:id`. **Show more** loads 20 more. Empty: "No videos you can watch yet."
- On my own profile: **Edit bio** (the same screening messages) and a link to Creator Studio.
- Blocked either way, or not a creator: "This profile isn't available."

**Creator Studio, `/studio`** (anyone who can upload: the Creator badge, Mentors, Specialists, Admins; the header link "Creator Studio" replaces "Upload video"):
- **My videos** (story 48), **Upload** (`/studio/upload`, story 43; `/videos/upload` redirects) and **Profile** (my bio, with a link to my public profile).
- In My videos, a rejected or removed video shows the reason; **Edit** and **Delete** as above.
- Story 45's messages replace the form when uploading isn't allowed.
- Anyone else who opens `/studio` sees "Creator Studio is for creators." with a link back.

**The bell (Sprint 4's planned bell, video notifications first):**
- A bell in the header on every signed-in page, with the unread count ("3 unread notifications" for screen readers; hidden at 0; "9+" above 9).
- Opening it lists the latest 50 (`GET /notifications`), newest first, unread ones marked. Opening one marks it read (`POST /notifications/{id}/read`) and goes to the video (`/videos/{id}`; a rejected or removed one to `/studio`).
- Shown kinds and their words, the same as the push sentences: **`VideoApproved`** "Your video is now published.", **`VideoRejected`** "There's an update on a video you uploaded.", **`VideoCommented`** "Someone commented on your video." (other kinds wait for their screens).
- The count refreshes when a page loads and every 60 seconds while the tab is visible.
- **`VideoCommented` (new kind):** sent to the uploader when a published comment is added to their video (a held comment, when a moderator approves it). Never for their own comments, and not between people who've blocked each other. At most one unread per video: further comments while it's unread don't add another.

**Phones:** every page above works from 360 px wide: one column, tap targets of at least 44 px, no sideways scrolling, the comment box stays above the on-screen keyboard.

### Moderation and publishing (built)

`PublishingService` is the one place that decides who can see and watch a video, and makes every move in and out of `Published`; `VideoModerationService` holds the queue, decisions, removing and restoring, and reports. Reviewers are Moderators and Admins.

- **Who sees what:** the uploader sees their own video at any status; reviewers see anything that has reached review (`PendingReview`, `Published`, `Rejected`, `Removed`); everyone else sees a video only while it is `Published`, only as a member of its community (see "Viewing, editing and deleting" below: `403 NotAMember`, being built), and never across a block. Anything else is `404 VideoNotFound`, on every endpoint: `GET /videos/{id}`, playback, a community's list, reporting. A community's list (`GET /communities/{id}/videos`) is for its members (and reviewers) and holds published videos only, newest published first.
- **The queue:** `PendingReview`, oldest submitted first, 20 per page, with the uploader's display name and roles, whether it is their first video (none of theirs published yet), the community, length, thumbnail, screening flag, and when the declaration was made. A reviewer gets a **15-minute** playback link (`GET /moderation/videos/{id}/playback`, `no-store`); members' links last `Video:PlaybackMinutes` (60).
- **Approve** `{ submittedAt, kidSafe? }` or **Reject** `{ submittedAt, reason, note? }`. `submittedAt` is the version the reviewer saw (`409 ChangedDuringReview` otherwise); a second decision is `409 NotAwaitingReview`; never your own (`403 CannotReviewOwn`). Reasons (snake_case): `unsafe`, `privacy`, `child_identifiable`, `poor_quality`, `off_topic`, `rights`, `other`; `other` needs a note; notes up to 500 characters (`400 ReasonRequired`, `ReasonInvalid`, `NoteRequired`, `NoteTooLong`). The uploader sees `rejectionCode` (camelCase) and the note as `rejectionReason`.
- **Every decision writes, in one transaction with the status move:** a `video_reviews` row (decision, reason, note, kid-safe, reviewer), an audit entry (`video.approved` with `{ kidSafe }`; `video.rejected` with the reason code and whether there was a note, never the note), and a notification to the uploader.
- **Refused by processing:** when Bunny is done with a video that is over 360 seconds or 1 GB, or that it couldn't encode, the video becomes `Rejected` with `failureCode` (`VideoTooLong`, `VideoTooLarge`, `NotAVideo`, `ProcessingFailed`; shown to the uploader and reviewers), never reaches the queue, is deleted from Bunny at once, and the uploader gets a `videoRejected` notification (once, in the same transaction). There is nothing left to play (`404`). If Bunny can't be reached for the delete, `provider_deleted_at` stays empty and the daily cleanup retries it. A good video goes to `PendingReview`, i.e. the queue.
- **Daily cleanup** (`VideoCleanupJob`, 03:00 UTC, catch-up at startup, off with `Video:CleanupScheduleEnabled=false`; one run at a time): an upload stuck over 2 hours (a `Draft` whose link has expired → `UploadExpired`; `Uploaded`/`Processing` 2 hours after the file arrived → `ProcessingTimedOut`) is first checked with Bunny, so a missed callback finishes normally. Otherwise it becomes `Failed`, the uploader gets a `videoFailed` notification, it's audited (`video.timed_out`), and the Bunny copy is removed. Then every refused or failed video whose Bunny copy is still there (`provider_deleted_at` empty) is removed again. **Changing (decided):** a video its uploader deleted keeps its Bunny copy for 30 days and is removed by this job after that, unless it has an open report (then it waits until the report is resolved); today it is removed at once. 200 of each per run; if Bunny can't be reached, the rest waits for the next run. Logs counts only.
- **Remove** `{ reason, note? }` (any reviewer, `Published` only, else `409 NotPublished`): status `Removed`, hidden from everyone but the uploader and reviewers at once (every read checks the status). Writes `video_removals` evidence (who, why, the uploader, community, title and description as they were), marks the video's open reports `Actioned`, audits `video.removed`, notifies the uploader. The provider's copy stays.
- **Restore** (Admins only, `Removed` only, else `409 NotRemoved`): back to `Published` with its original `publishedAt`; the evidence row is kept and marked restored; audits `video.restored`; notifies the uploader.
- **Reports:** see "Reporting a video" below; built. Moderators list open video reports (`GET /moderation/reports?type=video`, oldest first; any other type is `400 ReportTypeNotSupported` for now) and dismiss them (`video.report.dismissed`). A dismissed report still counts as that person's one report.
- **Creator badge:** an Admin grants or removes it with `PUT /users/{id}/creator { granted, reason }` (reason 1–500 characters, kept in the audit entry `user.creator.granted` / `user.creator.removed`; setting what's already there changes nothing and isn't audited). `PUT /users/{id}/roles` refuses `Creator` and leaves it as it is, like Admin.
- **Stale queue alert:** an hourly job (`ReviewQueueAlertJob`; off with `Video:QueueAlertEnabled=false`, which tests set) notifies every Admin when the oldest waiting video has waited more than 24 hours, at most once per 24 hours, and audits `videos.review_queue.stale` with the wait in hours and how many Admins were told.
- **Notifications** (the minimal in-app "bell"): `notifications` rows hold a kind (`videoApproved`, `videoRejected`, `videoRemoved`, `videoRestored`, `videoFailed`, `reviewQueueStale`) and a video id, never text. `GET /notifications` gives the 50 newest and the unread count; `POST /notifications/{id}/read` marks one read (`404` for someone else's).

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/communities/{id}/videos?cursor=` | A community's published videos, newest first (members and reviewers; `403 NotAMember`) |
| POST | `/videos/{id}/report` | `{ reason, note? }` → `204`, once per person |
| GET | `/moderation/videos?cursor=` | The queue (`ModeratorOnly`) |
| GET | `/moderation/videos/{id}/playback` | A 15-minute link for a reviewer |
| POST | `/moderation/videos/{id}/approve` | `{ submittedAt, kidSafe? }` → `{ videoId, status }` |
| POST | `/moderation/videos/{id}/reject` | `{ submittedAt, reason, note? }` |
| POST | `/moderation/videos/{id}/remove` | `{ reason, note? }` |
| POST | `/moderation/videos/{id}/restore` | Admins only |
| GET | `/moderation/reports?type=video&cursor=` | Open video reports, oldest first |
| POST | `/moderation/reports/{id}/dismiss` | → `204` |
| PUT | `/users/{id}/creator` | `{ granted, reason }` (Admins only) |
| GET | `/notifications` · POST `/notifications/{id}/read` | Your notifications; mark one read |

New errors: `400` ReasonRequired, ReasonInvalid, NoteRequired, NoteTooLong, CannotReportOwn, ReportTypeNotSupported; `403` KidSafeAdminOnly, NotAdmin, NotAMember; `404` CommunityNotFound, ReportNotFound; `409` NotPublished, NotRemoved, VideoNotReady.

### Viewing, editing and deleting; views, comments and likes (decided, being built)

Every endpoint here needs a signed-in member: anyone with a community role (Parent, Mentor, Specialist, Creator) under the existing `CommunityMember` policy (decided). Blocking works both ways, as for posts: a video, comment or like count from someone who has blocked the reader, or whom the reader has blocked, never appears.

- **Who can see a video (decided).** In this order:
  1. The uploader: their own video at any status (even after leaving its community). Reviewers: anything that has reached review.
  2. Unknown, deleted, not `Published`, or across a block: `404 VideoNotFound`.
  3. `Published` but the reader hasn't joined its community: **`403 NotAMember`** with only **`communityId` and `communityName`**, so the page can say "Join {community} to watch" with a **Join** button, as for posts. No title, thumbnail, uploader, length, counts or anything else about the video (decided; changed December 2026 from "nothing at all", which left no way to join). A community the reader can't see (archived, or Monthly for a non-parent) is `404 VideoNotFound` instead.
  4. Otherwise it's shown.
  The same order applies to the playback link, views, comments, likes and reporting.
- **Playback (decided):** a signed link that expires after 60 minutes (`Video:PlaybackMinutes`), issued only to someone who can see the video as above (reviewers: 15 minutes). `no-store`.
- **Editing (decided):** `PUT /videos/{id} { title, description?, confirmed? }`, the uploader only (`404` for anyone else), not while `Removed` (`409 VideoRemoved`). Same limits as uploading (title 1–80, description up to 500). Screened again:
  - blocked words: `422 ContentBlocked`, nothing changes;
  - personal details: `422 PersonalDetailsWarning` until resent with `confirmed: true`;
  - text screening only flags, on a `Published` video: back to `PendingReview` (hidden from members until approved again, with a new `submittedAt`);
  - clean text: saved; a `Published` video stays published. `editedAt` is set ("Edited"). Editing a video waiting for review changes its `submittedAt`, so a reviewer who opened the old version gets `409 ChangedDuringReview`.
  Audited (`video.edited`, whether it went back to review; never the text).
- **Deleting (decided):** `DELETE /videos/{id}`, the uploader only: hidden from everyone at once, everywhere (lists, links, comments, likes). The Bunny copy is removed by the daily cleanup 30 days later, unless the video has an open report; the row stays, marked deleted, as evidence.
- **Views (decided):** `POST /videos/{id}/view` records one view per person per video (a unique row; sending it twice, even at the same moment, counts once) → `200 { viewCount }`. Anyone who can see the video; the uploader's own views don't count (assumed, Q12). The view count is shown with the video to everyone who can see it (assumed, Q12).
- **Comments and likes (decided): the Sprint 4 rules, shared code.** Post and video comments and likes go through the same code, so they follow one set of rules:
  - only on a `Published` video, by someone who can see it;
  - comments 1–1,000 characters, screened like post comments (blocked words, personal details, flagged → waits for a moderator as post comments do), house rules accepted, verified email, not suspended;
  - one like per person per video or comment (the key), so liking twice, even at the same moment, counts once; unliking something not liked is harmless;
  - rate limits shared with posts: 30 comments and 120 likes an hour per person, across posts and videos (assumed, Q13);
  - edit and delete your own comment; the uploader can't delete others' comments (as for posts) (assumed, Q14);
  - comments, oldest first, 50 a page; comments by blocked people are hidden.
- **A video** gains `likeCount`, `commentCount`, `viewCount`, `isLiked`, `editedAt`. **A video comment** looks like a post comment, with `videoId` instead of `postId`.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/videos/{id}` | One video (rules above) |
| PUT | `/videos/{id}` | Edit title and description, screened again |
| DELETE | `/videos/{id}` | Delete your own: hidden at once; removed from Bunny after 30 days unless reported |
| GET | `/videos/{id}/playback` | A 60-minute signed link, members only |
| POST | `/videos/{id}/view` | Record my view (once) → `{ viewCount }` |
| GET · POST | `/videos/{id}/comments` | Comments (`?cursor=`) · comment `{ body, confirmed? }`, rate-limited |
| PUT · DELETE | `/video-comments/{commentId}` | Edit or delete your own comment |
| PUT · DELETE | `/videos/{id}/like` | Like or unlike → `{ videoId, likeCount, isLiked }` |
| PUT · DELETE | `/video-comments/{commentId}/like` | Like or unlike a comment → `{ commentId, likeCount, isLiked }` |

New errors: `403` NotAMember (for a published video), HouseRulesNotAccepted, EmailUnverified, AccountSuspended; `404` CommentNotFound; `409` VideoRemoved; `422` ContentBlocked, PersonalDetailsWarning; `429` RateLimited.

**Database (a new migration `VideoEngagement`, after `Sessions` and `CommentLikes`):** `video_views` (video, user, viewed_at; key (video, user)); `video_comments` (as `post_comments`, with `video_id`); `video_likes` (key (video, user)); `comment_likes` and `video_comment_likes` (key (comment, user)); on `videos`: `edited_at`, `like_count`, `comment_count`, `view_count` (kept with each change, as posts keep theirs).

### The video feed (decided, built)

**Built (December 2026):** `GET /feed/videos` (`Videos/VideoFeedService.cs`, tests in `VideoFeedTests`), "not interested" and blocking a video's creator, below. The web swipe feed uses it.

- **Who:** a signed-in **Parent** (`ParentOnly`; others `403`).
- **What's in it (decided):** videos that are `Published` (approved) in **every community the parent has joined**, Monthly groups included, and **none** of these:
  - in an archived community;
  - deleted, removed, or with a failure;
  - the parent's own;
  - already seen by the parent (a row in `video_views`);
  - from someone the parent has blocked, or who has blocked them;
  - with an **open report whose reason is `child_safety`** (decided). That is a new report reason for videos and posts, alongside `harmful`, `harassment`, `spam`, `personal_info` and `other`.
- **Order (decided): newest first, mixed fairly.**
  - Videos are taken newest published first.
  - No community may have **more than 3 of any 10 in a row**, across page boundaries too. When the next newest would be a 4th, the newest video from another community goes in its place, and the skipped one comes as soon as it's allowed.
  - When nothing else is allowed (no other community has videos left, or every one that does already has 3 of the last 9, which happens when fewer than four communities have videos), the newest video goes next anyway, so the feed never ends early.
  - Ties on time are broken by id, so the order is always the same for the same videos.
- **Replaceable (decided):** the ordering lives behind `IVideoRanker` (it gets the filtered candidates and gives back their order, the same order whatever order they arrive in; the feed pages through it). **Built:** `Api/Videos/VideoRanker.cs` (`FairMixRanker`). The rule above is the default ranker; Sprint 8 recommendations can replace it without touching the filters or the endpoint.
- **Paging (decided): 10 at a time**, with an opaque `cursor`. The cursor holds when the feed was opened and how far the parent has got.
  - The order is worked out from the videos **published and seen by the time the feed was opened**. So watching a video, or a new upload, doesn't move the next page: no repeats and no gaps.
  - Blocks, child-safety reports, removals, deletions and archiving are applied as each page is read, so they take effect at once (a page may then hold fewer than 10).
  - The ranker looks at the newest 500 eligible videos (`Video:FeedPoolSize`); older ones aren't in the feed (assumed, Q15).
  - A cursor that's broken or older than 24 hours is `400 CursorInvalid`; the app starts again from the top.
  - Opening the feed again (no cursor) starts fresh, without what was seen in the meantime.
- **Response:**
  - `{ items, nextCursor, allCaughtUp, joinedNothing }`.
  - `allCaughtUp` is true when nothing is left after this page (`nextCursor` null).
  - `joinedNothing` is true when the parent hasn't joined any community, so the screen says "Join a community to see videos"; `allCaughtUp` is then true too.
- **Each item (decided):** `videoId`, `title`, `creatorDisplayName`, `communityName`, `thumbnailUrl`, `durationSeconds`, `likeCount`, `commentCount`, `isLiked`, and a signed `playback` link (60 minutes, as above).
  - The creator's name comes from a `PublicProfile` view that holds only the display name.
  - No email, real name, child detail, community id of a Monthly group's child, or anything about other members.
  - `no-store`.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/feed/videos?cursor=` | Parents: the next 10 videos from my communities, mixed fairly |
| POST · DELETE | `/videos/{id}/not-interested` | Hide a video from my feed for good, or undo. `204`; for a video I can't see, the usual `404` / `403 NotAMember` |
| POST | `/videos/{id}/block-creator` | Block the video's uploader, as blocking a post's author (both ways, never told, no id revealed). `204`; my own video `403 CannotBlockSelf` |

Each item also carries `creatorId` (for the link to `/creators/:id`) and `hasCaptions` (false until captions exist); `playback` is `{ url, expiresAt, captions }`, as `GET /videos/{id}/playback`. A video that stops being published between pages leaves the order, so a later page can skip one video (assumed acceptable).

Errors: `400` CursorInvalid; `403` (not a Parent). It reads `videos`, `community_memberships`, `video_views`, `video_likes`, `user_blocks`, `content_reports` and the new `video_not_interested` (user, video, created_at; key (user, video); migration `VideoFeed`).

### The swipe feed (web) (decided, being built with a stub API)

**The home page is the feed (decided).**
- `/home` is a full-screen vertical video feed for Parents. Every sign-in lands there.
- **The Family Dashboard moved to `/dashboard`** (the Sprint 9 home feed sections go there too).
- People without the Parent role are sent to `/communities`.
- A slim bar over the feed always shows **Family** (`/dashboard`) and **Communities** links, and the account menu.

**Playing (decided)**
- **The HLS playback link** (`GET /videos/{id}/playback`):
  - iPhone and Android phone browsers play it themselves;
  - desktop browsers without HLS support load **hls.js**, only when needed;
  - no provider player or iframe.
- An expired link is renewed quietly.
- **One video plays at a time.** It starts **muted** when at least 60% of it is in view; every other video pauses.
  - **One tap** pauses or plays.
  - The **speaker** button unmutes, and that choice is remembered until the tab is closed (`sessionStorage`).
- **Reduced motion or Save-Data:** nothing starts by itself (it waits for Play), and moving between videos jumps instead of sliding.
- **Loading:**
  - only the **current and next** videos are given a source; all others show only their thumbnail, which stays until the video can play;
  - on a slow connection, hls.js starts at the lowest quality and steps up.
- **Failure:** "This video couldn't play." with **Try again**, which fetches a new playback link and tries once more. Nothing else on the page changes.
- **Captions:** a **CC** button appears only when the video has captions, and turns them on or off.

**Moving**
- The feed snaps one video at a time: swipe up or scroll for the next, down for the previous.
- On a computer: the arrow keys, Page Up/Down and the mouse wheel.
- **Next** and **Previous** buttons are always there.

**On each video**
- The title, the creator's display name, the community's name, and like and comment counts.
- **Like:**
  - it changes at once and is sent in the background;
  - on an error it goes back, with "We couldn't save your like. Try again.";
  - one like per person, as Sprint 4.
- **Comments:** a panel that slides up from the bottom (instantly with reduced motion), with the Sprint 4 comment list and form for that video (screening messages included). Escape or **Close** closes it and returns focus to the Comments button.
- **Share:** copies the in-app link (`/videos/{id}`) and says "Link copied. Only members of {community} can watch it."
- **Report:** the existing report dialog (reasons include `child_safety`).
- **Block {creator}:** asks first. Their videos then leave the feed at once, as everywhere.
- **Not interested:**
  - hides that video for this person at once, with **Undo** for a few seconds;
  - it never comes back in their feed;
  - it doesn't affect anyone else or the creator.
  - (API needed: `POST` / `DELETE /videos/{id}/not-interested`, and the feed leaves those videos out.)

**Ends and breaks**
- **End of the feed:** a "You're all caught up" card with a link to **Your communities**. Nothing joined: "Join a community to see videos" with a link to Discover.
- **"Take a break?"** after **20 minutes of playing time**:
  - the video pauses;
  - a card offers **Keep watching** and **Go to Family**;
  - the count starts again after 10 minutes with nothing playing, or after Keep watching.
- **Switching the reminder off:** a new `/settings` page has a **Take a break reminders** switch (on by default). (API needed: a per-account setting, `GET` / `PUT /users/me/settings`; the stub keeps it per account in the browser.)

**Accessible (decided)**
- Every control is a real button with a label that says what it does and to what, e.g. "Like 'Sleep tips' (12 likes)", "Unmute", "Comments on 'Sleep tips' (3)", "Block Sam".
- Each video is a labelled region, and a polite live region announces "Video 3: Sleep tips, from Month 4" when a new one comes into view.
- Focus is visible.
- Tap targets are at least `--touch-target`.
- Colours, sizes and timings come only from `theme.css`.

**On the API (December 2026):** the web feed uses `createVideoFeedApi` (feed pages, playback, likes, comments, reports, blocks, not interested). Tests still use the stub `VideoFeedApi`, which can make playback or likes fail on demand. The "Take a break" setting stays in the browser until `GET` / `PUT /users/me/settings` is built.

**Built on the web (December 2026):** the feed (`components/VideoFeed.tsx`: paging, keys, Next/Previous, live region, end cards), likes with rollback, the comments panel (`VideoComments.tsx`), Share, Report, Block (asks first) and Not interested (with Undo), and "Take a break?" (`lib/breakTimer.ts`) with the `/settings` switch. `/videos/{id}` (the Share link's page) is built too: see story 52. **Not built yet:** `/creators/{id}` (the creator name isn't a link yet).

## API endpoints (all under `/api/v1`)

| Method | Path | Purpose |
|--------|------|---------|
| POST | `/videos/uploads` | `{ communityId, title, description?, fileName, contentType, sizeBytes, confirmedRights, confirmed? }` → `201 { video, uploadUrl, protocol, uploadHeaders, uploadExpiresAt }`. The community must exist (`404 CommunityNotFound`) and the uploader must have joined it (`403 NotAMember`). Rate-limited |
| POST | `/videos/{id}/uploaded` | The browser's "upload finished". Checks with Cloudflare and returns the video. Calling it twice is harmless |
| GET | `/videos/{id}` | Your own video at any status; anyone else's only when `Published`; otherwise `404` |
| GET | `/videos/mine?cursor=` | Your videos, newest first, 20 per page (also `/me/videos`, with review results) |
| GET | `/creators/{id}?cursor=` | A creator's profile and their published videos in my communities |
| PUT | `/me/creator-profile` | Write my creator bio `{ bio, confirmed? }`, screened |
| GET | `/users/me/export` | My data as JSON, once an hour (see "Account deletion and data export") |
| DELETE | `/users/me` | Delete my account `{ password }`; published posts and comments stay as "Former member" |
| DELETE | `/videos/{id}` | Delete your own: hidden at once, then removed from Cloudflare |
| POST | `/webhooks/video` | Cloudflare's callback (signature, no sign-in) |
| GET · POST | `/moderation/videos…` | See "Moderation and publishing" above |
| POST · HEAD · PATCH | `/dev/tusupload` · `/dev/tusupload/{providerId}` | Development only, Fake provider with `Video:FakeUploadUrl`: a tus stand-in for Bunny's upload endpoint (signed headers checked, bytes discarded, the video is ready after `Video:FakeProcessingSeconds`). Fake thumbnails don't load locally |

All built. The browser sends the file itself to `uploadUrl` with tus and the `uploadHeaders`, without cookies (see "Uploading over 200 MB").

- **A video:** `id`, `title`, `description`, `status` (camelCase: `awaitingUpload` … `failed`), `failureCode`, `thumbnailUrl`, `durationSeconds`, `createdAt`, `isMine`, `rejectionReason` and `rejectionCode` (the uploader and reviewers only), `communityId`, `publishedAt`, `isKidSafe` (Admins only, else `null`), and `author { displayName }`. No provider ids, user ids, emails, file names or sizes in responses.
- **Errors (problem+json, PascalCase codes as in Sprint 4):**
  - `400`: TitleEmpty, TitleTooLong, DescriptionTooLong, VideoTypeNotAllowed, VideoEmpty, VideoTooLarge, RightsNotConfirmed, ReasonTooLong;
  - `403`: NotACreator, AccountSuspended, EmailUnverified, HouseRulesNotAccepted, NotModerator, CannotReviewOwn;
  - `404`: VideoNotFound;
  - `409`: NotAwaitingReview, ChangedDuringReview, UploadNotReceived (the browser said "finished" but Cloudflare has no file);
  - `422`: ContentBlocked, PersonalDetailsWarning;
  - `429`: RateLimited;
  - `502`: VideoServiceUnavailable, when Cloudflare can't be reached. The web app says "Video uploads aren't working right now. Try again later."

## Database

**videos:**
- **Who and what:** `id`, `uploader_id`, `provider_video_id` (unique), `title`, `description`, `status`.
- **The file:** `content_type`, `declared_size_bytes`, `size_bytes`, `duration_seconds`, `thumbnail_at_seconds`, `failure_code`.
- **Times:** `upload_expires_at`, `created_at`, `uploaded_at`, `processed_at`, `deleted_at`.
- **Review:** `submitted_at`, `flagged_by_screening`, `reviewed_at`, `reviewed_by_id`, `rejection_reason` (≤ 500).
- **`xmin`** row version.
- **Indexes:** (`uploader_id`, `created_at` desc); the review queue (`submitted_at`) where `PendingReview` and not deleted; (`status`, `upload_expires_at`) for the expiry job.

Migration `Videos`. Deleting a user deletes their video rows. Account deletion (`DELETE /users/me`, see "Account deletion and data export") also removes their videos from the video service, retrying later if it's down.

**Audit actions:** `video.processed` (no actor), `video.approved`, `video.rejected`, `video.deleted`.

**Jobs (not built):** the daily job:
- marks `AwaitingUpload` videos whose address expired as `Failed`;
- deletes deleted and failed videos from Cloudflare, and removes their rows after 30 days (`Posting:RetentionDays`).

**Never logged:** titles, descriptions and file names, like post text.

## Watching (spec only, not built)

This part covers playing a video, captions, reporting, and the phone test. The feed, "My videos" and the review screen still come later: until then a video opens from a direct link or from the upload page.

### Who can watch

- **Replaced (decided):** see "Viewing, editing and deleting" above. Members of the video's community can watch a `Published` video (non-members: `403 NotAMember` with only the community's id and name); the uploader once it's processed; reviewers anything that reached review. The uploader asking before processing finishes gets `409 VideoNotReady`.

### Playback (adaptive streaming, signed addresses that expire)

- **Cloudflare plays it.** The browser fetches Cloudflare's HLS manifest itself: `https://customer-<CODE>.cloudflarestream.com/<TOKEN>/manifest/video.m3u8`. The manifest lists several resolutions, and the player picks one to match the connection and switches as it changes. Cloudflare says not to cache, proxy or store manifests, so the API only gives out the address.
- **The token** takes the place of the video id, as for thumbnails: the same RS256 JWT, signed locally with the Stream signing key (`sub` = video id, `kid`, `exp`). It has no `downloadable` claim, so it can't download the MP4, and no `accessRules`: Cloudflare checks IP rules all through playback, and a phone that moves from Wi-Fi to mobile data would be cut off.
- **Expiry:** `Video:PlaybackMinutes` (60; Cloudflare allows at most 24 hours). Cloudflare's docs don't say whether a video that's already playing keeps working after its token expires (the segments may need it too). So the web app doesn't rely on it: when playback stops with a network or `403` error, it asks for a new address and carries on from the same second, once; a second failure shows "This video stopped. Try again." (assumed, Q8).
- **The local stand-in** has no encoder (no `ffmpeg`), so it can't stream adaptively: it serves the original file at a signed development address, `GET /api/v1/dev/videos/{providerId}/file?exp=&sig=` (HMAC-SHA256 with `Video:Local:SigningKey`, the same expiry), with range requests so seeking works. Expired or wrong signature → `403`. The web app treats both the same way.
- **The answer is never cached** (`Cache-Control: no-store`), and addresses are never logged: a token is a key to the video until it expires.

### Captions

- **Optional, added by the uploader** after processing (`PendingReview`, `Published` or `Rejected`). One file per language; sending a language again replaces it. At most 5 languages per video.
- **WebVTT only** (`.vtt`, the only format Cloudflare accepts). The API checks that the file starts with `WEBVTT` and is valid UTF-8; anything else is `400 CaptionNotWebVtt`. Up to 512 KB (`Video:MaxCaptionBytes`; Cloudflare allows 10 MB, and 10 minutes of captions is about 20 KB): larger is `400 CaptionTooLarge`. Empty is `400 CaptionEmpty`.
- **Language:** a BCP 47 tag, as Cloudflare requires, limited to a language and optional region (`en`, `es`, `en-GB`; pattern `^[a-z]{2,3}(-[A-Z]{2})?$`), else `400 CaptionLanguageInvalid`. The label shown ("English") comes from the tag.
- **Screened like a description:** the caption text goes through `IContentScreeningService`. Blocked text is `422 ContentBlocked`. Captions added to a `Published` video don't send it back to review (assumed, Q9); flagged captions are recorded for the moderation console later. Caption text is never logged.
- **Stored by the provider.** Cloudflare: `PUT /accounts/{id}/stream/{uid}/captions/{language}` (multipart field `file`), `DELETE` the same address. The local stand-in keeps them in its folder. Our `video_captions` table records which languages exist.
- **How the player gets them:** Cloudflare adds captions to the manifest, but its docs don't say whether caption tracks work with signed addresses. So the API serves them itself: `GET /videos/{id}/captions/{language}.vtt` (same viewer rules; fetched from Cloudflare with the API token, cached for 5 minutes in memory), and the player adds them as `<track>` elements. The player hides the manifest's own subtitle tracks so they don't appear twice; the phone test checks Safari, which reads the manifest itself (assumed, Q10).
- **Not now:** Cloudflare's automatic captions (`…/captions/{language}/generate`) (Q11).

### Reporting a video

- **Any signed-in viewer** can report a video they can watch, except their own (`400 CannotReportOwn`): the same reasons as posts (`harmful`, `child_safety`, `harassment`, `spam`, `personal_info`, `other`; an open `child_safety` report keeps the video out of the feed) and an optional note of up to 500 characters (`400 NoteTooLong`). Reporting the same video again changes nothing (`204` both times).
- **Stored in `content_reports`** with a new target type `Video`. This adds the `note` column that Sprint 4 left for the report endpoint. Post and comment reports stay unbuilt.
- **Built** (see "Moderation and publishing"). Moderators list and dismiss open video reports; removing a video marks its open reports `Actioned`. A unique index on (`target_type`, `target_id`, `reporter_id`) makes a second report add nothing.
- **What it does now:** keeps the report for the moderation console (the web console isn't built). The daily job, when built, must not remove a deleted video that has an open report. No auto-hide (as Sprint 4, Q15).
- Rate-limited like post reports (per user). Notes are never logged.

### More endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/videos/{id}/playback` | `{ url, kind: 'hls' \| 'file', expiresAt, captions: [{ language, label, url }] }` |
| GET | `/videos/{id}/captions/{language}.vtt` | A caption file (`text/vtt`) |
| PUT | `/videos/{id}/captions/{language}` | Add or replace (multipart field `file`), the uploader only → `200 { language, label }` |
| DELETE | `/videos/{id}/captions/{language}` | Remove, the uploader only → `204` |
| GET | `/dev/videos/{providerId}/file?exp=&sig=` | Development only, local provider: the original file, with range requests |

- **New errors:** `400` CaptionEmpty, CaptionNotWebVtt, CaptionTooLarge, CaptionLanguageInvalid, TooManyCaptions, CannotReportOwn, NoteTooLong, ReasonInvalid; `403` NotUploader (captions on someone else's video they can see); `409` VideoNotReady; `502` VideoServiceUnavailable as before.
- **Database:** `video_captions` (`video_id`, `language`, `size_bytes`, `flagged_by_screening`, `created_at`; unique (`video_id`, `language`); deleted with the video). `content_reports` gets `Video` as a target type, `note` (≤ 500), and a unique index on (`target_type`, `target_id`, `reporter_id`) so a second report adds nothing. Migration `VideoPlayback`.
- **Audit actions:** `video.captions.added`, `video.captions.removed` (language only).

### Web player

- **The `<video>` element**, with `controls`, `playsinline`, `preload="metadata"`, and the thumbnail as `poster`. Safari (including every iPhone browser) plays HLS itself; other browsers use `hls.js`, loaded only on the watch page so the rest of the app doesn't get bigger. The local stand-in's `file` addresses play directly.
- **Starts low on slow connections:** `hls.js` starts from its bandwidth estimate and caps the quality at the player's size on screen, so a phone isn't sent 1080p.
- **Errors:** after one silent renewal, "This video stopped. Check your connection and Try again." Loading shows the poster and a spinner that screen readers hear as "Loading video".

### The phone test

A real phone, or Chrome's phone emulation if no phone is available (the write-up says which). On a slow connection (Chrome's "Slow 4G" and "3G" profiles, or the phone's own network limits), against Cloudflare when its settings are available, otherwise the local stand-in (which can't show quality changes). Record:
- time until the first frame, and whether the poster shows straight away;
- the starting quality and whether it changes (`hls.js` level, or Safari's video size);
- stalls: how many and how long, seeking, and what happens when the connection drops and comes back;
- captions: shown, switchable, and not shown twice;
- a token that expires during playback (with `Video:PlaybackMinutes` set to 1);
- the Report dialog and the caption form on a narrow screen (tap targets at least 44px).

The write-up goes in `docs/testing/` with the date, the device or emulation, the browser, the network profile and the provider, and no personal details or account names.

## Questions for you

1. **Who uploads (decided December 2026):** every community role, Parents included; every video is still reviewed first.
2. **Children in videos:** forbid identifiable children other than the uploader's own, with the rights checkbox as the only check before review?
3. **Where videos live:** one app-wide library, or each video belongs to a community, with that community's members only?
4. **Limits:** MP4, MOV and WebM; 200 MB; 10 minutes; 5 a day. Larger files would need resumable (tus) uploads, which is more work.
5. **Statuses:** add `AwaitingUpload` and `Failed` to your five?
6. **Review:** always review every video, even when post review is turned off?
7. **Data location:** Cloudflare stores and processes the videos outside Azure. Is that acceptable for the privacy policy?
8. **Playback addresses:** valid 1 hour, renewed silently once when they stop working? Shorter is safer if an address is shared; longer means fewer renewals.
9. **Captions after publishing:** screened only, or back to review like an edited post?
10. **Caption files:** served by our API (certain to work with signed videos) instead of relying on Cloudflare's manifest tracks?
11. **Automatic captions:** Cloudflare can generate captions in 12 languages, English and Spanish included. Want them, and is that acceptable for the privacy policy?
12. **Views:** the uploader's own views don't count, and everyone who can see a video sees its view count? (Or only the uploader?)
13. **Rate limits:** one shared allowance for posts and videos (30 comments, 120 likes an hour), or separate ones?
14. **Comments on your video:** can the uploader delete other people's comments on it? (Posts: no.)
15. **Feed size:** is the newest 500 eligible videos enough, or should older ones come after?
16. **Deleting an account with reported videos:** delete the videos (and their copies) anyway, keeping only the reports? Or keep a video that has an open child-safety report, hidden, until a moderator has looked?
17. **Export:** once an hour per person enough?
18. **Swipe feed:** start muted at 60% in view; a "Take a break?" reminder after 20 minutes of playing time, starting again after 10 minutes without playing; "Not interested" hides only that one video (not similar ones)?

# SPEC: Sprint 6: Live Learning Platform (sessions, waitlist, joining, notices; being specified)

Scope (from `mvp.md`): **Frontend:** Live Session List, Event Registration, Live Session UI. **App tier:** Attendance Logic, Capacity Logic, Waitlists. **Backend:** Azure Communication Services Integration. **Deliverables:** Create Sessions, Join Sessions, Attend Sessions.

**This pass builds the API only:** sessions, registration with capacity and a waitlist, joining (Azure Communication Services tokens), host controls, screened in-session chat, reporting, and notices. **Not in this pass:** the session pages and call UI, attendance tracking, phone dial-in, Teams interop. Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**, listed at the end.

## Rules

### Hosts and sessions

- **Only Mentors and Creators host (decided).** Anyone else creating a session gets `403 NotAHost`: Parents, Specialists, Moderators and Admins included, unless they also hold Mentor or Creator. The host is the person who created the session; one host per session (assumed, Q1).
- **A session:** title (1–80 characters), description (up to 1,000), a community it belongs to (the host must be a member; only its members can see and register, like videos), start time, length (15–180 minutes), and capacity (2–100 attendees, not counting the host) (assumed, Q2). Title and description are screened like posts (`422 ContentBlocked`, `PersonalDetailsWarning`). Starts must be at least 30 minutes ahead and at most 90 days ahead (assumed, Q2).
- **Statuses:** `Scheduled` → `Cancelled` (by the host or a Moderator/Admin, any time before it ends), or it simply ends (`endsAt` passed: shown as `Ended`, computed, never stored). A cancelled session stays visible to its registrants as cancelled; nobody can register or join.
- **Changing** (the host only, before it starts): title, description, start time, length, capacity. A **change** that matters to attendees is a new start time or length (attendees notified) (assumed, Q3). Lowering capacity below the number already registered is refused (`409 CapacityBelowRegistered`) (assumed, Q3); raising it promotes from the waitlist at once.

### Registration, capacity and the waitlist

- **Who can register:** members of the session's community, verified and not suspended, as for posting; not the host. Before the session ends and while it isn't cancelled.
- **While there's room** the person is `Registered`. **When it's full** they join the waitlist (`Waitlisted`), in the order they asked (first come, first served). Registering twice changes nothing. The response says which, and the waitlist position.
- **Leaving** (registered or waitlisted) is allowed until the session ends. A registered person leaving frees a place.
- **Promotion:** whenever a place frees up (someone leaves, is removed by the host, or capacity goes up), the first person on the waitlist becomes `Registered` and is told (a notice, see below). Promotions stop once the session has started (assumed, Q4): a place freed after the start stays empty.
- **Safe when two happen at once (decided).** Every registration, leave and promotion runs in one transaction that first locks the session row (`SELECT … FOR UPDATE`), then counts and decides. So two people leaving at the same moment promote two *different* waitlisted people, and two promotions racing for one place promote exactly one; the session is never over capacity, and nobody is promoted twice. A database check backs this up: one row per (session, person).

### Joining: Azure Communication Services tokens

- **Each session has one Azure Communication Services room** (invite-only; ACS deprecated open rooms), created with the session and deleted when it's cancelled or a day after it ends. Only people the API adds can enter; the room is the access control.
- **Tokens are issued by the API only (decided)**, by `POST /sessions/{id}/join`, and only to: the host, or a `Registered` attendee who hasn't been removed; inside the **join window**, from 15 minutes before the start until the end (assumed, Q5); while the session isn't cancelled, and, for attendees, isn't locked. Anyone else: `403 NotRegistered`, `RemovedFromSession`, `SessionLocked`, or `409 OutsideJoinWindow` (with `opensAt`). The token's scope is calls only (`voip`), never chat.
- **Short-lived:** 60 minutes, the shortest ACS allows (assumed, Q6); the web app asks for a new one before it runs out. The token, the ACS user id and the room id are returned to that person only, never stored in logs. The ACS identity for each person is created on first join and kept on the registration row.
- **Attendance (decided, for Mentor ratings in Sprint 7):** when a `Registered` attendee is given a join token inside the join window, the API records that they attended (`session_attendance`: session, person, first joined at; one row per person per session, so joining again changes nothing). Simple, and needs nothing from hosts; the trade-off is that someone who got a token and dropped straight away still counts. The host isn't recorded as attending their own session.
- **Roles in the room:** the host is `Presenter` (can mute and remove from their own call screen); attendees are `Attendee`; a muted attendee is `Consumer` (listen and watch only).
- **The secret** (the ACS connection string) comes only from an environment variable (`Calls__Acs__ConnectionString`), never appsettings or code, as for the video service. `Calls:Provider` picks `Fake` (dev and tests: no Azure) or `Acs`. `ICallProvider` is the only code that talks to ACS.

### Host controls

All audited (who, which session, whom; never chat text). Only the host, or a Moderator/Admin, can use them.
- **Mute / unmute** an attendee: the host's call screen mutes them at once (ACS Presenter feature); the API also makes them `Consumer` in the room, so they stay muted if they rejoin, until unmuted (back to `Attendee`). A muted attendee also can't send chat (`403 MutedInSession`) (assumed, Q7).
- **Remove** an attendee: their registration becomes `Removed` (they can't register again for this session, and a place frees up, promoting the waitlist); they're taken out of the room, their tokens are revoked, and the host's call screen drops them at once. (ACS revocation can take up to 15 minutes; taking them out of the room is what stops a rejoin.)
- **Lock / unlock:** while locked, no attendee gets a new token and no one is added to the room; people already in the call stay. The host can still join.

### No recording (decided)

Sessions are never recorded: the API never starts ACS call recording, has no recording endpoint and no recording settings, and a test checks that no code calls the recording API. The call screen says "This session isn't recorded." Hosts are told not to record with other tools (house rules); we can't prevent screen capture.

### In-session chat, screened (decided)

- ACS chat tokens can't be made read-only (any chat token can send), so **chat goes through our API, not ACS chat**: `POST /sessions/{id}/chat` (1–500 characters), screened like comments (`422 ContentBlocked`; personal details: `422 PersonalDetailsWarning`, resend with `confirmed`), and `GET /sessions/{id}/chat?after=` (the web app asks every 3 seconds while in the session) (assumed, Q8).
- Only people who can join right now (host and registered, not removed, inside the window) can read and send. Rate limit: 20 messages a minute per person (assumed, Q8). The host or a Moderator can delete a message (audited).
- **Kept 30 days after the session ends**, so reports can be checked, then deleted by a daily job, unless reported (assumed, Q9). Chat text is never logged.

### Reporting inside a session

A **Report** button on the call screen reports the session, a participant, or a chat message: the same reasons as posts and an optional note (up to 500). Stored in `content_reports` with new target types `Session`, `SessionParticipant`, `SessionChatMessage`; once per person per target; the reported person isn't told. Anyone who can join can report; the host can't be reported by themselves. Moderators list and dismiss them in the existing report list (`GET /moderation/reports?type=session`), as for videos.

### Notices (in-app and email)

Through `NotificationService`: an in-app notification row (kind + session id, no text), and an email. Emails are sent after the notification is saved (a dispatcher sends rows not yet emailed, so a failed change never emails and nothing is emailed twice); they say what happened and link to the session, without the session's description, and nothing personal is logged. In dev, emails are written to the log as now; Azure Communication Services email later.

| Notice | To whom | When |
|--------|---------|------|
| `sessionReminder24h` | everyone `Registered`, and the host | 24 hours before the start |
| `sessionReminder15m` | the same | 15 minutes before the start |
| `sessionPlaceOpened` | the waitlisted person promoted | at the promotion ("You have a place") |
| `sessionChanged` | everyone `Registered` and waitlisted | new start time or length |
| `sessionCancelled` | everyone `Registered` and waitlisted | when cancelled |

- **Reminders** come from a job every 5 minutes: once each per person, per kind and per start time (a unique row), so a moved session reminds again for its new time. Someone who registers less than 24 hours before gets only the 15-minute reminder. A run that was missed catches up, but no reminder is sent after the start.
- People who leave, are removed, or are only waitlisted get no reminders.

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 61 | **Create a session:** As a Mentor or Creator, I want to schedule a live session for a community I'm in. | Title, description, community, start, length, capacity; checked and screened; others get `403 NotAHost`. | Not built |
| 62 | **Change or cancel:** As the host, I want to change or cancel my session. | Attendees are told about a new time or length, and about a cancellation. | Not built |
| 63 | **Register or join the waitlist:** As a member, I want a place in a session. | "You're registered" or "You're number 3 on the waitlist". Leaving is one tap. | Not built |
| 64 | **Get a place from the waitlist:** As a waitlisted parent, I want to know when a place opens. | A notice and an email: "You have a place in {session}". | Not built |
| 65 | **Reminders:** As an attendee, I want reminders 24 hours and 15 minutes before. | One of each, in-app and by email. | Not built |
| 66 | **Join:** As an attendee, I want to join when it's time. | Join opens 15 minutes before; before that, "Opens at 6:45 pm". The call starts on my device. | API: not built; UI later |
| 67 | **Host controls:** As the host, I want to mute or remove someone and lock the session. | Takes effect at once; removed people can't come back; locked means no one new joins. | Not built |
| 68 | **Chat:** As an attendee, I want to chat during the session. | Messages appear within a few seconds; blocked words and personal details are handled as in posts. | Not built |
| 69 | **Report:** As an attendee, I want to report something during a session. | A Report button for the session, a person or a message; "Thanks, a moderator will look at this." | Not built |

## API endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| POST | `/sessions` | Create (Mentor/Creator) → `201`. **Built** |
| GET | `/communities/{id}/sessions?cursor=` | A community's sessions that haven't ended, soonest first, 20 a page (members; cancelled ones only for their host and registrants). **Built** |
| GET | `/sessions/{id}` | One session: details, places left, waitlist length, my status (`registered`, `waitlisted` + position, `removed`, none); status `scheduled`/`live`/`ended`/`cancelled`. **Built** |
| PATCH | `/sessions/{id}` | Change (host, before the start; a new time moves the call room). **Built**; notices and waitlist promotion not yet |
| POST | `/sessions/{id}/cancel` | Cancel (host, Moderator, Admin; deletes the call room). **Built**; notices not yet |
| POST · DELETE | `/sessions/{id}/registration` | Register (or waitlist) → the session with `myStatus` and `waitlistPosition` · leave → `204`. Per-user `membership` rate limit. **Built**; the place-opened notice is saved in-app and marked for email (the email dispatcher isn't built) |
| POST | `/sessions/{id}/join` | `{ token, expiresAt, acsUserId, roomId, role }`, `no-store` |
| POST | `/sessions/{id}/participants/{userId}/mute` · `/unmute` · `/remove` | Host controls |
| POST | `/sessions/{id}/lock` · `/unlock` | Host controls |
| GET · POST | `/sessions/{id}/chat` | Read (`?after=`) · send `{ text, confirmed? }` |
| DELETE | `/sessions/{id}/chat/{messageId}` | Host or Moderator |
| POST | `/sessions/{id}/report` | `{ target: 'session' \| 'participant' \| 'message', targetId?, reason, note? }` → `204` |

Errors: `400` validation (TitleEmpty, TitleTooLong, …, ReasonInvalid, NoteTooLong); `400` CannotRegisterOwn; `403` NotAHost, NotHost, NotRegistered, RemovedFromSession, SessionLocked, MutedInSession, NotAMember; `404` SessionNotFound; `409` OutsideJoinWindow, SessionCancelled, SessionStarted, SessionEnded, CapacityBelowRegistered; `400` NothingToChange, StartTooSoon, StartTooFar, DurationInvalid, CapacityInvalid; `422` ContentBlocked, PersonalDetailsWarning; `429` RateLimited; `502` CallServiceUnavailable.

## Database (migration `Sessions`)

- `sessions`: id, community_id, host_id, title, description, starts_at, duration_minutes, capacity, status (`Scheduled`/`Cancelled`), acs_room_id, locked_at, cancelled_at, created_at, updated_at.
- `session_registrations`: session_id, user_id (unique together), status (`Registered`/`Waitlisted`/`Removed`/`Left`), requested_at (waitlist order), registered_at, muted, acs_user_id, updated_at.
- `session_chat_messages`: id, session_id, author_id, text (≤ 500), flagged_by_screening, created_at, deleted_at, deleted_by.
- `session_reminders_sent`: session_id, user_id, kind, starts_at (unique together), sent_at.
- `notifications`: add session_id (nullable, set null on delete), `email` (send this one by email too: session notices yes, video notices no) and emailed_at; the dispatcher reads `email AND emailed_at IS NULL`.
- Built (migration `Sessions`): the entity is `LiveSession` (table `sessions`); registrations are keyed by (session_id, user_id); checks on capacity, length, blank title or chat text, `Cancelled` ⇔ `cancelled_at`, and `Registered` needs `registered_at`. A community with sessions can't be deleted; a host's sessions, and everything under them, go with the host's account.
- `content_reports`: target types `Session`, `SessionParticipant`, `SessionChatMessage`.
- Audit actions: `session.created`, `session.changed`, `session.cancelled`, `session.locked`, `session.unlocked`, `session.participant.muted`, `.unmuted`, `.removed`, `session.chat.deleted`, `session.report.dismissed`.

## Questions for you

1. **One host per session**, the creator? Or co-hosts?
2. **Limits:** title 80, description 1,000, 15–180 minutes, 2–100 attendees, 30 minutes to 90 days ahead?
3. **Changes:** only a new time or length notifies attendees? And lowering capacity below the number registered is refused rather than moving people to the waitlist?
4. **Promotions** stop when the session starts?
5. **Join window:** 15 minutes before the start until the end?
6. **Token lifetime:** 60 minutes (the ACS minimum), renewed by the app?
7. **Muted attendees** can't chat either?
8. **Chat:** through our API with 3-second refresh (needed for screening), 20 messages a minute?
9. **Chat kept** 30 days after the session, then deleted unless reported?


# SPEC: Sprint 7: Parent Mentor Program (Mentor applications; being specified)

Scope (from `mvp.md`): **Frontend:** Mentor Directory, Mentor Profiles. **App tier:** Application Workflow, Mentor Ranking. **Backend:** Mentor Database. **Deliverables:** Mentor Applications, Mentor Listings, Mentor Ratings.

**This pass builds the Mentor application and its review only (decided):** the API, and an Applications screen in the web admin console. **Not in this pass:** a web form for applying (applicants use the API for now), the mentor directory, mentor profiles, ratings and ranking. Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**, listed at the end.

## Rules

### Replacing `role_requests` for Mentors (decided)

- Mentor approval moves from Sprint 1's `role_requests` to Mentor applications, so it lives in one place. **Specialists keep `role_requests`** unchanged.
- Picking Mentor at sign-up still creates the account, but no `role_requests` row: the person then applies (below). Until approved they have no community role, as today (communities are `403`; the web app says they open once approved). Someone can also apply later from any account.
- Mentor `role_requests` already pending stay decidable the old way (`GET /users/role-requests`, approve/reject) until none are left. They aren't converted: they have no references and no code-of-conduct acceptance.

### Applying

- **Who:** any signed-in account that isn't already a Mentor, isn't suspended, and has a **verified email** (`403 EmailUnverified`; this rule holds even while `Auth:RequireEmailVerification` is off) (decided).
- **What they send:**
  - a short statement of why they want to mentor and their experience (1–2,000 characters), screened like posts (`422 ContentBlocked`; personal details are allowed here, since it goes only to Admins) (assumed, Q1);
  - **exactly two references (decided):** for each, a name (1–100) and how to reach them: an email address and/or a phone number (at least one, checked for shape) (decided), and how they know the applicant (up to 200) (assumed, Q2). The two must be different people (not the same email or phone) and not the applicant's own email (`400 ReferencesInvalid`);
  - **acceptance of the current Mentor code of conduct (decided):** the version they accepted, recorded with the time (`409 CodeOfConductOutdated` if it isn't the current version; `400 CodeOfConductNotAccepted` without it).
- **One open application per person** (Submitted, InReview, Approved or Suspended): another is `409 ApplicationExists`. After a rejection they can apply again after 30 days (`409 TooSoonToReapply` with `reapplyFrom`) (assumed, Q3).
- Applicants can see their own application's status and history of status changes, **without reviewer notes** (`GET /mentor-applications/mine`). They can't edit it after sending; they can withdraw it while Submitted or InReview (assumed, Q4): it's deleted with its references.

### The code of conduct

Versioned like the house rules: `codes_of_conduct` (version, text, published_at), version 1 seeded with a written first draft (`Data/RulesSeed.cs`, seven points) for the content team to check (Q5). `GET /mentor-code-of-conduct` returns the current version and text. Publishing a new version doesn't affect applications already sent; approved Mentors aren't asked to accept again in this pass (Q5).

### Statuses and who changes them

Reviewers are **Admins only** (`AdminOnly`), since approving grants a role (assumed, Q6). Allowed moves, each needing the status it starts from:

| From | To | Effect |
|------|----|--------|
| Submitted | InReview | An Admin has started reviewing |
| Submitted or InReview | Approved | The Mentor role is granted (`user_roles.granted_by` = the Admin) |
| Submitted or InReview | Rejected | Final; they may reapply after 30 days |
| Approved | Suspended | The Mentor role is removed; they keep their account and other roles |
| Suspended | Approved | Reinstated: the Mentor role is granted again |

- Anything else is `409 StatusChangeNotAllowed`. An application that changed since the Admin opened it is `409 ChangedDuringReview` (the request carries the status they saw), so two Admins acting at once can't both change it.
- **A reviewer note goes with every change** (decided): internal, Admins only, never shown to the applicant (assumed, Q7), up to 2,000 characters; **required** for Rejected and Suspended (assumed, Q7), optional otherwise. Notes are never logged.
- **Every change writes, in one transaction (decided):** the new status; a `mentor_application_events` row (from, to, who, when, note); the role grant or removal; an **audit entry** (`mentor_application.status_changed` with from and to, never the note or references); and a **notification to the applicant** (decided).
- Suspending here is about the Mentor role only; suspending the whole account stays a separate Admin action.

### Telling the applicant (decided)

Every status change, and the application being received, notifies the applicant in-app and by email (`mentorApplicationReceived`, `…InReview`, `…Approved`, `…Rejected`, `…Suspended`, `…Reinstated`). The notification holds the kind and the application id, never notes. Emails go through the notification email dispatcher: only after the change is saved, once each, with a link to the app and no notes or reference details. In dev they're written to the log as now.

### References are other people's data

- Shown only to Admins, on the application. **Never logged**, never in audit entries, notifications or emails, never returned to the applicant after sending (they see "2 references").
- Deleted 90 days after a final decision (Rejected, or Approved), by a daily job; the application keeps "2 references were checked" (assumed, Q8). Deleted at once if the application is withdrawn or the applicant deletes their account.

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 70 | **Apply to be a Mentor:** As a member with a verified email, I want to apply to mentor. | A statement, two references, and accepting the code of conduct. Refused clearly when something's missing. | API only (no web form in this pass) |
| 71 | **See my application:** As an applicant, I want to know where my application is. | Status and dates of each change; notified in-app and by email at each change. No reviewer notes. | API only |
| 72 | **Review applications:** As an Admin, I want a list of applications to work through. | Admin console → Applications: filter by status (Submitted first, oldest first), each showing name, when sent, status. | Not built |
| 73 | **Decide on an application:** As an Admin, I want to read an application and move it on. | The statement, both references with contact details, the code-of-conduct version and when it was accepted, and the history of changes with notes. Buttons only for allowed moves; a note box (required to reject or suspend). | Not built |
| 74 | **Suspend or reinstate a Mentor:** As an Admin, I want to suspend a Mentor and later reinstate them. | Suspend removes the Mentor role at once; Reinstate grants it again; both notify them. | Not built |

## API endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/mentor-code-of-conduct` | `{ version, text, publishedAt }` |
| POST | `/mentor-applications` | Apply `{ statement, references: [{ name, email?, phone?, relationship? }] ×2, codeOfConductVersion }` → `201` |
| GET | `/mentor-applications/mine` | My application: status, sent, history (status and time only), `referenceCount` |
| DELETE | `/mentor-applications/mine` | Withdraw (Submitted or InReview) |
| GET | `/admin/mentor-applications?status=&cursor=` | Admins: the list, oldest first, 20 a page |
| GET | `/admin/mentor-applications/{id}` | Admins: everything, including references and notes |
| POST | `/admin/mentor-applications/{id}/status` | Admins: `{ to, seenStatus, note? }` → the updated application |

Errors: `400` StatementEmpty, StatementTooLong, ReferencesInvalid, CodeOfConductNotAccepted, NoteRequired, NoteTooLong; `403` EmailUnverified, AccountSuspended, AlreadyAMentor, NotAdmin; `404` ApplicationNotFound; `409` ApplicationExists, TooSoonToReapply, CodeOfConductOutdated, StatusChangeNotAllowed, ChangedDuringReview; `422` ContentBlocked.

## Database (migration `MentorApplications`)

- `codes_of_conduct`: version (PK), text, published_at. Version 1 written (`Data/RulesSeed.cs`).
- `mentor_applications`: id, user_id, status, statement, code_of_conduct_version, code_of_conduct_accepted_at, submitted_at, updated_at, decided_at, references_deleted_at. A unique index on user_id where status is Submitted, InReview, Approved or Suspended (one open application).
- `mentor_application_references`: id, application_id, name, email, phone, relationship; a check that email or phone is set; deleted with the application.
- `mentor_application_events`: id, application_id, from_status, to_status, changed_by (null for the applicant's own submission), note, created_at.
- `notifications`: an application_id column (set null on delete) and the new kinds.
- Audit actions: `mentor_application.submitted`, `mentor_application.status_changed`, `mentor_application.withdrawn`.

## Web: the Applications screen (admin console)

A new **Applications** section in the admin console (`AdminPage`), Admins only:
- **List:** tabs or a filter for each status (Submitted selected first), oldest first, with "Load more". Each row: applicant's display name, when sent, status.
- **One application:** the statement; both references (name, email, phone, relationship); "Accepted code of conduct version N on {date}"; the history of changes with who, when and the note. Actions appear only for allowed moves (e.g. Submitted: Start review, Approve, Reject). Reject and Suspend need a note before the button works. A change that conflicts shows "Someone else changed this application. Here's the latest." and reloads it.
- Messages in plain language; uses `var(--…)` from `theme.css`; tap targets at least 44px; works with the stub API in tests.

## Ratings and ranking (decided, being specified)

**This part builds:** rating a Mentor after a session, screened reviews with a Report button, and the Mentor ranking, in the API. **Not in this pass:** the mentor directory and profile pages, and the web screens for rating (the ranking is available from the API).

### Who can rate, and when

- **Only a parent who attended (decided):** the rater has the Parent role and **attended** a session hosted by that Mentor (Sprint 6: they were given a join token inside the join window). Anyone else: `403 NotAnAttendee`; a non-Parent: `403 NotAParent`.
- **Once per session (decided):** one rating per rater per session (a unique key), so a second is `409 AlreadyRated`, even when two are sent at the same moment. A parent who attended three of a Mentor's sessions can rate three times.
- **Never yourself (decided):** the host can't rate their own session, even if they're also a Parent (`403 CannotRateSelf`).
- **The host must be a Mentor when rated:** sessions hosted by a Creator who isn't a Mentor can't be rated (`409 HostNotAMentor`). A Mentor suspended later keeps their ratings, but isn't ranked (below).
- **When:** from the session's end until 30 days after it (`409 RatingWindowClosed`, with `closedAt`) (assumed, Q9). The session must not have been cancelled.
- **Editing and deleting:** the rater can change their stars or review, or delete the rating, while the window is open (assumed, Q10). A change to the review is screened again.

### What a rating is

- **Stars:** a whole number from 1 to 5 (`400 StarsInvalid`).
- **A written review, optional:** up to 1,000 characters, **screened like comments (decided):** blocked words `422 ContentBlocked`; personal details `422 PersonalDetailsWarning` until resent with `confirmed`; text that screening only flags waits for a moderator (the stars count at once, the text is hidden until approved) (assumed, Q11). Never logged.
- **Shown** on the Mentor's ratings list (`GET /mentors/{id}/ratings`): stars, the review, the rater's display name, the session's date (not its title), newest first. Ratings from people the reader has blocked, or who have blocked them, are hidden from the list (they still count in the score).
- **Report button (decided):** `POST /mentor-ratings/{id}/report`, the same reasons as posts and an optional note, once per person (`content_reports`, new target `MentorRating`). The Mentor themselves can report a review of them. Moderators list and dismiss them in the existing report list (`?type=rating`), and can **remove** a rating: it's hidden and **stops counting** in the score; the rater is told; audited.

### The ranking formula (decided)

Mentors are ranked by a **Bayesian average**: each Mentor's average is pulled towards the average of all Mentors by a fixed number of imaginary "typical" ratings, so a Mentor with two 5-star ratings doesn't outrank one with forty 4.7s.

```
score = (C × m + S) / (C + n)

n = the Mentor's number of counted ratings
S = the sum of their stars
m = the average stars over every counted rating of every Mentor (all Mentors together)
C = 5   (the weight of the prior: 5 imaginary ratings of m)
```

- **Minimum to be ranked:** at least **5 counted ratings from at least 3 different parents** (`Mentors:MinRatingsToRank` = 5, `Mentors:MinRatersToRank` = 3). Below that the Mentor is listed as **New**, after the ranked Mentors, with no score shown.
- **Counted ratings:** every rating that hasn't been removed by a moderator or deleted by its rater, from any time (assumed, Q12). Hidden-because-blocked doesn't matter: the score is the same for everyone.
- **Who's ranked:** current Mentors only (holding the Mentor role, not suspended). If there are no counted ratings at all yet, m = 3.
- **Ties** (scores equal to 4 decimal places): more counted ratings first, then whoever became a Mentor first (earliest approval).
- **Shown:** the score rounded to 1 decimal place, the number of ratings, and the position. Worked out on each request (fine at this size); `Mentors:` settings change it without code.

**Worked example** (m = 4.2, C = 5):

| Mentor | Ratings | Average | Score | Ranked? |
|--------|---------|---------|-------|---------|
| Ana | 40 ratings from 25 parents, sum 188 | 4.70 | (5×4.2 + 188) / 45 = 209 / 45 = **4.64** | 1st |
| Ben | 5 ratings from 4 parents, all 5 stars (sum 25) | 5.00 | (21 + 25) / 10 = **4.60** | 2nd |
| Cal | 12 ratings from 8 parents, sum 42 | 3.50 | (21 + 42) / 17 = **3.71** | 3rd |
| Dee | 4 ratings, all 5 stars | 5.00 | not worked out | New (under 5 ratings) |
| Eve | 6 ratings, all from 2 parents | 4.83 | not worked out | New (under 3 parents) |

### Endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| POST | `/sessions/{id}/rating` | Rate the session's Mentor `{ stars, review?, confirmed? }` → `201` |
| PUT · DELETE | `/sessions/{id}/rating` | Change or delete my rating (window open) |
| GET | `/mentors/{id}/ratings?cursor=` | A Mentor's ratings, newest first, 20 a page, with `{ score?, ratingCount, ranked }` |
| GET | `/mentors/ranking?cursor=` | Ranked Mentors in order, then New ones: `{ position?, displayName, score?, ratingCount }` |
| POST | `/mentor-ratings/{id}/report` | `{ reason, note? }` → `204` |
| POST | `/moderation/mentor-ratings/{id}/remove` | Moderators: `{ reason, note? }`; stops it counting |

Errors: `400` StarsInvalid, ReviewTooLong, ReasonInvalid, NoteTooLong; `403` NotAParent, NotAnAttendee, CannotRateSelf; `404` SessionNotFound, RatingNotFound, MentorNotFound; `409` AlreadyRated, RatingWindowClosed, HostNotAMentor, SessionCancelled; `422` ContentBlocked, PersonalDetailsWarning.

### Database (migration `MentorRatings`)

- `session_attendance`: session_id, user_id (key), first_joined_at.
- `mentor_ratings`: id, session_id, mentor_id, rater_id (unique (session_id, rater_id)), stars (check 1–5), review (≤ 1,000), review_status (Published / Pending / Rejected), created_at, edited_at, removed_at, removed_by, removed_reason. A check that rater_id ≠ mentor_id. An index on (mentor_id) where removed_at is null, for the score.
- `content_reports`: target type `MentorRating`. Notifications: `mentorRatingRemoved` (to the rater). Audit: `mentor_rating.removed`, `mentor_rating.report.dismissed`.

### User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 75 | **Rate a Mentor:** As a parent who attended a session, I want to rate the Mentor. | 1–5 stars and an optional review, within 30 days; once per session. Refused clearly if I didn't attend. | API: not built |
| 76 | **Read ratings:** As a member, I want to see what parents say about a Mentor. | Stars, reviews, names, dates; the score once there are enough ratings, otherwise "New". | API: not built |
| 77 | **Report a review:** As a member or the Mentor, I want to report an unfair or harmful review. | Report button; moderators can remove it, and then it stops counting. | API: not built |
| 78 | **Find the best-rated Mentors:** As a parent, I want Mentors in a fair order. | The ranking by the formula above; New Mentors after. | API: not built |

## Questions for you

1. **Statement:** 1–2,000 characters, screened for blocked words but allowing personal details (only Admins see it)?
2. **References:** name, email and/or phone, and "how they know you"; is anything else needed (e.g. a second phone, permission to contact)?
3. **Reapplying:** allowed 30 days after a rejection?
4. **Withdrawing:** can an applicant withdraw while it's Submitted or In review?
5. **Code of conduct:** who writes it, and should approved Mentors accept new versions?
6. **Reviewers:** Admins only, or Moderators too?
7. **Notes:** internal only, required for Reject and Suspend? Or should the applicant see a reason when rejected or suspended?
8. **Keeping references:** delete them 90 days after the decision?
9. **Rating window:** from the end of the session until 30 days after?
10. **Changing a rating:** allowed (stars, review, delete) while the window is open?
11. **Flagged reviews:** the stars count at once and the text waits for a moderator?
12. **Old ratings:** count forever, or only the last 12 months?
13. **Attendance:** counted when a join token is issued (simple), or confirmed by the host after the session (more accurate, more work)?


# SPEC: Sprint 9: Home Feed Assembly (being specified)

Scope (from `mvp.md`): **Frontend:** Personalized Home Feed. **App tier:** Feed Composition Service. **Backend:** Feed API. **Sections:** Recommended Videos, Live Now, Upcoming Sessions, Suggested Communities, Suggested Mentors, Family Journey Updates. **Deliverable:** Parent Home becomes operational.

**This pass builds** the feed API and the home feed on `/dashboard` (the Family Dashboard, which moved from `/home` in December 2026 when `/home` became the swipe video feed) with the sections that can work today. **Not in this pass:**
- **Suggested Mentors:** hidden until the Sprint 8 recommender exists.
- **Recommended Videos:** a simple version (newest first). The Sprint 5 video feed (`IVideoRanker`, fair mix, skip seen) replaces it when it's finished.
- **Suggested Communities:** most-joined first. The Sprint 8 recommender replaces it.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Rules

### Who and where

- **Parents only** (`ParentOnly`; others `403`). The feed is the main part of `/dashboard`, below the existing family and groups cards (Sprint 2), which stay as they are.

### Sections (decided)

Each section is one `IFeedSection`: a key, a heading, whether it applies to this parent, and a loader that returns items and, for long sections, a cursor. Order on the page:

| Key | Heading | What's in it | Paged |
|-----|---------|--------------|-------|
| `journey` | Your family's journey | For each child: the current stage's text and this month's milestones (from the journey engine, as on the dashboard). Expecting: the pregnancy stage. No children: an "Add your child to see your journey" card | No |
| `liveNow` | Live now | Sessions happening now in communities I've joined, where I'm registered or there's room. Shown only when there's at least one | No (at most 5) |
| `upcomingSessions` | Upcoming sessions | Sessions in my communities that haven't started, soonest first; mine (registered or waitlisted) first. Not cancelled, flagged or from a blocked host | 5 a page |
| `videos` | Videos for you | `Published` videos from my communities, newest first. Not my own, not from a blocked person, none with an open `child_safety` report, none in archived communities | 5 a page |
| `communities` | Communities to join | Topic communities I haven't joined, not archived, the most-joined first | 5 a page |
| `mentors` | Mentors | Not shown until Sprint 8 | |

- **Never in any section:** archived communities; content across a block (either way); anything the parent couldn't open from the community page. Each section uses the same visibility checks as its own endpoints (videos: `PublishingService`; sessions: `SessionService`).
- **Items carry what the card needs and nothing personal.** That means ids, titles, display names, community names, times, counts and thumbnails. No emails, real names, or other families' children; the parent's own children's nicknames appear only in `journey`.

### Each section loads on its own (decided)

- `GET /feed/home` returns the **list of sections** that apply to this parent (keys and headings, in order) and whether this is the **new-parent** feed. It loads no items, so it's fast and can't fail because of a section.
- The web app then asks for each section separately (`GET /feed/home/sections/{key}`). Each section shows its own skeleton, then its items.
- **A failing section is hidden, not shown as an error.** On the server, each section runs with a **2-second time limit** (`Feed:SectionTimeoutMs`). A section that throws or runs out of time answers `503 SectionUnavailable`, and the web app hides it. Nothing else on the page changes, and there's no "Try again" (the next visit tries again).
  - The log gets the section key and the error type only, never ids or content.
- A section with nothing in it is hidden too (except `journey`, which always has its card).

### Cache (decided)

- The **first page of each section** is kept per person for **60 seconds** (`Feed:CacheSeconds`), in memory on the API server.
- Later pages aren't cached.
- The trade-off: a join, a block or a new video can take up to a minute to show in the feed. The community and video pages themselves are never cached.
- Joining or leaving a community, and blocking someone, clear that person's cached feed at once (assumed, Q1).
- With more than one API server this becomes a shared cache (Sprint 0 infrastructure).

### Paging (decided)

- `upcomingSessions`, `videos` and `communities` return **5 items** and a `nextCursor`. "Show more" asks for `?cursor=` and adds 5 more under the same heading.
- Cursors are opaque, like the other lists' cursors.

### The new-parent feed (decided)

A parent with **no children and no communities joined** gets the new-parent feed (`newParent: true`):
- `journey`: "Add your child to see your journey" (or the pregnancy stage once a due date is added), linking to `/children/new`.
- `communities`: the **starter communities**, the seeded Topic communities (`Data/CommunitySeed.cs`), most-joined first, then any other Topic communities.
- A short **"How The Village works"** card (fixed text in the web app: join communities, watch videos, come to live sessions).

The parent's first child or first join turns it into the normal feed.

### Endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/feed/home` | `{ newParent, sections: [{ key, heading }] }` |
| GET | `/feed/home/sections/{key}?cursor=` | `{ key, items, nextCursor }`; `503 SectionUnavailable` when the section failed or ran out of time; `404` for an unknown or hidden section |

### Performance (to be measured)

- **Seed:** `dotnet run --project Api -- seed-load-test` (Development only) makes:
  - **1,000 parents**, each with a family of 1–2 children and their monthly groups, plus 3–6 Topic communities joined;
  - **200 Topic communities**, about **3,000 published videos** and about **400 sessions**.
- **Cleanup:** `dotnet run --project Api -- clear-load-test` removes all of it. The emails end in `@loadtest.village.test`.
- **Measure:** `scripts/measure-feed.sh` signs in as 50 of the test parents. For each, it times `GET /feed/home` plus every section, first with an empty cache and then cached. It reports the median and the 95th percentile.
- The results go here: date, machine, database, the numbers. **Target** (assumed, Q2): every section under 300 ms at the 95th percentile with an empty cache, and under 50 ms cached.

| Measured | Not yet |
|----------|---------|

### User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 79 | **My home feed:** As a parent, I want one page with what's relevant to my family. | `/dashboard` shows my family's journey, sessions live now and coming up, videos and communities to join, each in its own section. | Not built |
| 80 | **A broken part doesn't break the page:** As a parent, I want the rest of the page to work when one part can't load. | A failing or slow section is hidden; the others show as normal. | Not built |
| 81 | **A welcoming start:** As a new parent with nothing set up, I want to know where to begin. | Adding my child, starter communities and how The Village works. | Not built |
| 82 | **More of a section:** As a parent, I want to see more sessions, videos or communities. | "Show more" adds 5 more under the same heading. | Not built |

## Questions for you

1. **Cache:** clear a person's cached feed at once when they join, leave or block someone, so those show straight away?
2. **Speed target:** under 300 ms per section at the 95th percentile with an empty cache, under 50 ms cached?
3. **Live now:** show sessions with room even if I'm not registered (so I can register and join), or only ones I'm registered for?


# SPEC: Sprint 10: Kids Zone (PIN, gate and a simple Kids Home; being specified)

Scope (from `mvp.md`): **Frontend:** Kids Home, Watch Screen, Learning Playlists. **App tier:** Age-Based Recommendations. **Backend:** Playlist Service, Kids Recommendation APIs. **Deliverables:** Kids Home, Video Viewing, Learning Paths.

**This pass builds:**
- the parent's **Kids Zone PIN**;
- **entering Kids Zone** from the dashboard for one child;
- an **API-enforced gate**, so leaving, settings and links all need the PIN;
- a **simple Kids Home** of kid-safe videos for the child's age;
- **no trackers or ads** (enforced by a Content Security Policy), **no automatic next video** unless the parent turns it on, a **watch history per child** the parent can view and clear, and optional **daily watch-time reminders** (added December 2026).

**Not in this pass:** the Watch Screen, Learning Playlists (Playlist Service), age-based kids recommendations, and the mobile app.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Rules

### The PIN (decided)

- **One PIN per parent account:** 4 to 6 digits (`400 PinInvalid`). Only Parents (`ParentOnly`).
- **Stored hashed**, with the same salted, slow hashing ASP.NET Identity uses for passwords (`IPasswordHasher`). The PIN itself is never stored, logged, audited or sent back.
- **Too easy is refused** (`400 PinTooEasy`) (assumed, Q1):
  - one digit repeated (`1111`, `000000`);
  - a straight run up or down (`1234`, `98765`).
- **Setting or changing it needs the account password** (`PUT /kids-zone/pin { pin, password }`; a wrong password is `400 PasswordIncorrect`). So a child who learns the PIN can't change it.
  - A forgotten PIN is replaced the same way.
  - It can't be set from inside Kids Zone.
  - Setting it clears any lockout.
  - Audited as `kids_zone.pin_set` (no PIN).
- `GET /kids-zone/pin` says only whether a PIN is set: `{ pinSet, lockedUntil? }`.

### Wrong PINs and the lockout (decided)

- **After 5 wrong PINs in a row, PIN entry is locked for 5 minutes.** While locked, every PIN gets `429 PinLocked` with `lockedUntil` and `Retry-After`, right or wrong.
- A right PIN resets the count. When the lock ends, the count starts again from 0.
- Counted **on the server, per parent account** (not per device). Each check updates the count in **one locked transaction**, so 10 guesses sent at once still get only 5 tries before the lock.
- A lockout is audited (`kids_zone.pin_locked`). The parent isn't told separately; the lock itself is all that shows (assumed, Q2).
- Kids Zone endpoints without a valid Kids Zone cookie: `403 NotInKidsZone`.

### Entering Kids Zone (decided)

- On the dashboard, **Kids Zone** asks **which child**: each child's card shows their age range (as in Sprint 2).
  - Expecting children can't be chosen (`409 ChildNotBorn`).
  - Only children in the parent's own family can be chosen: anyone else's is `404`, as for every child endpoint.
- **A PIN must be set first** (`409 PinNotSet`): the web app asks for one, with the account password, then goes on.
- `POST /kids-zone/enter { childId }` sets the **Kids Zone cookie**:
  - **`village_kids`**: HttpOnly, Secure, `SameSite=Strict`, signed and encrypted with ASP.NET Data Protection. It holds the parent's user id, the child's id and when Kids Zone started.
  - It has no expiry date (it lasts until leaving with the PIN), so closing the tab and coming back lands in Kids Zone again.
  - It's only valid with the same signed-in parent: a cookie for another account, or one that doesn't decrypt, is ignored and removed.
- Audited as `kids_zone.entered` (child id, never the nickname).

### The gate: the API enforces Kids Zone (decided)

While a valid Kids Zone cookie is present, the API answers **only**:
- `GET /kids-zone/home`, `GET /kids-zone/videos`, `GET /kids-zone/videos/{id}/playback`;
- `POST /kids-zone/watch` and `GET /kids-zone/today` (watch time, below);
- `POST /kids-zone/exit` and `POST /kids-zone/continue` (both with the PIN);
- `GET /kids-zone/pin` (to show the lock);
- `GET /users/me` (so the app knows who's signed in, and that Kids Zone is on: `kidsZone: { childId }`);
- token refresh.

**Everything else gets `403 KidsZoneActive`**, sign-out and every settings, community, post, video, session, family and admin endpoint included. So a child who opens a new tab or types an address still can't reach the parent's account. The web app sends every page to `/kids` while Kids Zone is on.

### Leaving, settings and links (decided)

- **Leaving**, opening **settings**, or opening **any link** from Kids Home all show the PIN pad.
- `POST /kids-zone/exit { pin }`:
  - The right PIN clears the cookie (`204`, audited `kids_zone.left`), and the app goes where the child tapped: the dashboard, settings, or the link.
  - A wrong PIN is `400 PinIncorrect` with `triesLeft`. The lockout above applies.
- **Signing out** isn't possible from inside Kids Zone. If the parent's account is signed out some other way (a password reset elsewhere, an expired session), Kids Zone ends with it: the cookie is worthless without the parent's sign-in, and the app shows the sign-in page.

### Kids Home (decided, simple)

- **The child's nickname and age range** at the top, shown only on the parent's device, from the family the parent already sees. The nickname is never logged.
- **Videos for {age range}**, newest first, 10 at a time (`GET /kids-zone/videos?cursor=`):
  - only videos an **Admin marked kid-safe** (Sprint 5), and `Published`;
  - from communities the **parent has joined** that **fit the child's age range**: their Monthly group, or Topic communities tagged with that age range;
  - not archived, no open `child_safety` report, never from someone the parent has blocked or who has blocked them.
- **Tapping a video plays it in place** with the existing signed link (`GET /kids-zone/videos/{id}/playback`, 60 minutes, only for a video in the list above).
- Kids Home has **no comments, likes, reactions, sharing, creator names, community names, links out, search or uploads**: just titles, thumbnails, lengths and playback.
- **No free-text boxes anywhere in Kids Zone (decided):** the only input is the PIN pad, which is digit buttons, not a text field. A test checks that Kids Zone pages contain no text inputs or text areas.
- Nothing yet: "No videos for {age range} yet."

### No trackers or ads (decided)

- **The app has no third-party trackers, analytics or ads, and Kids Zone never will.** Nothing about a child is sent anywhere but our API and the video service.
- **Enforced, not just promised.** The web app sets a **Content Security Policy** (a `<meta>` tag in `index.html` until hosting can send the header). Scripts, styles, fonts, frames and connections are limited to our own site, the API (`VITE_API_BASE_URL`), and for images and video the video service's CDN. So a third-party script, pixel or ad frame added by mistake would be blocked by the browser.
- **A test fails** if `index.html` loads any script from another site, or if the policy allows more than those places.
- Video and thumbnail requests from Kids Zone send **no referrer** (`referrerpolicy="no-referrer"`), so the video service doesn't learn which page they came from.

### When a video ends (decided)

- **The next video doesn't start by itself (default).** When a video ends, Kids Zone shows **Watch again** and **Back to videos**.
- **The parent can turn on "Play the next video"** for each child (`PUT /family/children/{id}/kids-zone-settings`, not from inside Kids Zone). When it's on, the next video in the list starts after a 5-second countdown, with a large **Stop** button. With reduced motion, the countdown is a plain number, not an animation.

### Watch history (decided)

- **Kept per child:** which video, when it started, and how many seconds were watched. The web app reports it with `POST /kids-zone/watch { videoId, seconds }` while a video plays (every 15 seconds and when it stops); the API adds the seconds to that viewing.
- Only from inside Kids Zone, for the child the Kids Zone cookie names, and only for videos in that child's list.
- **The parent sees it** per child: "Watch history" on the dashboard child card (`GET /family/children/{id}/watch-history?cursor=`), newest first, 20 a page, with the video's title, thumbnail, when and for how long. A video that is no longer kid-safe or published shows as "No longer available", without a title.
- **The parent can clear it** for one child (`DELETE /family/children/{id}/watch-history`, `204`). It's gone for good, and today's watching time starts again from 0.
- Entries older than **90 days** are removed by the daily cleanup (assumed, Q5).
- Only that parent sees it (another family's child is `404`, as for every child endpoint). Never logged, never shown to creators or moderators.
- It belongs in the person's data export and account deletion: when the personal-data framework (Sprint 5, "Account deletion and data export") is built, add a `kidsWatchHistory` provider. Deleting a child deletes their history.

### Daily watch-time reminders (decided)

- **Optional, per child, off by default.** In the child's Kids Zone settings the parent picks a daily amount from 15 to 240 minutes, or none.
- **A day is the parent's day.** The parent's time zone is taken from their browser when they save the setting (an IANA name such as `Europe/London`). It's stored with the setting, and today's watching time is counted from midnight there.
- **When today's time reaches the amount:**
  - the playing video stops, and Kids Zone shows "That's today's watching time. Ask a grown-up.";
  - videos can't be played (the playback link is refused with `403 DailyTimeReached`);
  - carrying on needs the parent's PIN: `POST /kids-zone/continue { pin }` allows **15 more minutes** each time (the same lockout as leaving).
- **The parent is also told once that day:** an in-app notification (`kidsDailyTimeReached`) holding the child's id only, never the nickname.
- `GET /kids-zone/today` returns `{ watchedSeconds, limitSeconds?, reached }` so Kids Home can show the screen at once.

### Endpoints (all under `/api/v1`, not built)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/kids-zone/pin` | `{ pinSet, lockedUntil? }` |
| PUT | `/kids-zone/pin` | Set or change `{ pin, password }` → `204` (not from inside Kids Zone) |
| POST | `/kids-zone/enter` | `{ childId }` → sets the Kids Zone cookie, `{ childId, nickname, ageRange }` |
| POST | `/kids-zone/exit` | `{ pin }` → clears the cookie, `204` |
| GET | `/kids-zone/home` | `{ nickname, ageRange }` |
| GET | `/kids-zone/videos?cursor=` | Kid-safe videos for the child: `{ items: [{ videoId, title, thumbnailUrl, durationSeconds }], nextCursor }` |
| GET | `/kids-zone/videos/{id}/playback` | A signed link for one of those videos (`403 DailyTimeReached` once the day's time is used) |
| POST | `/kids-zone/watch` | `{ videoId, seconds }` → `204`: adds to today's watching and the history |
| GET | `/kids-zone/today` | `{ watchedSeconds, limitSeconds?, reached }` |
| POST | `/kids-zone/continue` | `{ pin }` → 15 more minutes today |
| GET · DELETE | `/family/children/{id}/watch-history` | The parent: the child's history (`?cursor=`) · clear it |
| GET · PUT | `/family/children/{id}/kids-zone-settings` | The parent: `{ playNext, dailyMinutes?, timeZone }` |

Errors: `400` PinInvalid, PinTooEasy, PinIncorrect (with `triesLeft`), PasswordIncorrect, DailyMinutesInvalid, TimeZoneInvalid, SecondsInvalid; `403` DailyTimeReached; `403` KidsZoneActive, NotInKidsZone; `404` ChildNotFound, VideoNotFound; `409` PinNotSet, ChildNotBorn; `429` PinLocked (with `lockedUntil`).

### Database (migration `KidsZone`)

- `kids_zone_pins`: user_id (key, cascades with the account), pin_hash, failed_attempts (check ≥ 0), locked_until, updated_at.
- Nothing stored about being in Kids Zone: that's the cookie.
- `kids_watch_history`: id, child_id (cascades with the child), video_id (set null if the video row goes), started_at, seconds (check ≥ 0); index on (child_id, started_at desc).
- `kids_child_settings`: child_id (key, cascades), play_next (default false), daily_minutes (null or 15–240), time_zone, extra_minutes_today and extra_minutes_date (the PIN's 15-minute extensions), updated_at.
- Notifications: `kidsDailyTimeReached` (with a child id, at most once per child per day).
- Audit: `kids_zone.pin_set`, `kids_zone.pin_locked`, `kids_zone.entered`, `kids_zone.left`, `kids_zone.continued`, `kids_zone.history_cleared`, `kids_zone.settings_changed`.

### User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 83 | **Set a Kids Zone PIN:** As a parent, I want a PIN only I know. | 4–6 digits, not too easy, set with my password; I can change or replace it the same way. | Not built |
| 84 | **Hand over the device:** As a parent, I want to start Kids Zone for one child. | From the dashboard, pick a child by age range; Kids Home opens full screen. | Not built |
| 85 | **Keep my child in Kids Zone:** As a parent, I want leaving, settings and links to need my PIN. | The PIN pad appears; 5 wrong tries lock it for 5 minutes; a new tab or typed address still shows Kids Zone. | Not built |
| 86 | **Videos for my child:** As a parent, I want only suitable videos. | Admin-approved kid-safe videos for my child's age, from my communities, nothing else to tap but Play. | Not built |
| 87 | **One video at a time:** As a parent, I want videos to stop when they end. | Watch again / Back to videos; "Play the next video" only if I turn it on for that child. | Not built |
| 88 | **What my child watched:** As a parent, I want to see and clear each child's watch history. | Per child, newest first, with when and how long; Clear history removes it. | Not built |
| 89 | **Enough for today:** As a parent, I want a reminder when my child has watched a set amount. | Optional per child, 15–240 minutes a day in my time zone; then Kids Zone stops and needs my PIN for 15 more minutes; I get a notification. | Not built |
| 90 | **Nothing following my child:** As a parent, I want no trackers or ads. | None in the app; the browser blocks any third-party script or frame. | Not built |

## Questions for you

1. **Easy PINs:** refuse repeated digits and straight runs (1111, 1234, 4321)?
2. **Lockouts:** just the 5-minute lock, or also tell the parent (a notification) that someone tried wrong PINs?
3. **Infants:** allow Kids Zone for children under 12 months (to show baby videos), or only from 12 months?
4. **Mobile app:** answered (December 2026): Kids Zone tokens replace the parent's tokens on the phone; see "Mobile app", "Kids Zone on the phone".
5. **Watch history:** keep 90 days?
6. **Daily time:** 15 more minutes per PIN entry, or let the parent choose how many?
7. **Watch time while paused:** only seconds actually playing count (the plan), not time spent on Kids Home?

# SPEC: Sprint 11: AI Family Assistant and Resource Search (being specified)

Scope (from `mvp.md`): **Frontend:** AI Chat Interface. **App tier:** Prompt Management, Context Injection, Safety Layer. **Backend:** Azure OpenAI Integration. **Deliverables:** Family AI Assistant, Journey Guidance, Resource Search.

**This pass builds:**
- a **library of resources** (articles, guides and services from outside sources) that Admins add, edit and mark as reviewed;
- **Resource Search** over reviewed resources only, for every signed-in user;
- the **Family Assistant**, a chat for Parents that answers only from retrieved reviewed resources, shows its sources and says it isn't medical advice;
- **Journey Guidance**, a dashboard card with reviewed resources for each child's age range;
- **prompt management** (a versioned prompt table), **context injection** (age ranges only) and a **safety layer**: safe guidance with local emergency contacts for danger topics, and **Azure AI Content Safety** on both the question and the answer (added December 2026);
- **daily message limits and a reply length cap**, conversation deletion after 30 days or on request, **account export and deletion** (the personal-data framework from Sprint 5 is built in this sprint), a **Report** button on each answer, and a **50-question eval set** that runs in CI and in the app whenever a prompt changes (added December 2026).

**Not in this pass:** the mobile app, voice, AI-written resources, resources uploaded as files (a resource links to its source), and meaning-based ("vector") search.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Rules

### Resources (decided)

- **A resource is a link to something worth reading**, with our own summary. It has:
  - **title** (1–120 characters) and **summary** (1–1,000 characters, plain text);
  - **source**: the source's name (1–100 characters, e.g. "NHS") and its **https** link (up to 500 characters);
  - **age ranges**: one or more of the Sprint 2 codes (`expecting`, `0-11m`, `12-35m`, `3-5y`, `6-8y`, `9-12y`, `13-17y`);
  - **topics**: one or more from a fixed list (assumed, Q1): `sleep`, `feeding`, `potty`, `development`, `behaviour`, `health`, `safety`, `school`, `screen-time`, `work`, `self-care`, `relationships`;
  - **reviewer name** and **reviewed date**: who checked it (a named, qualified person such as "A. Okafor, health visitor"; up to 100 characters) and when;
  - **status**: Draft, Reviewed or Archived.
- **Only Admins** create, edit, review, archive and restore resources (`AdminOnly`). Each of these is audited (ids and statuses, never the text).
- **Statuses:**
  - A new resource is **Draft**. Drafts are seen only in the Admin screen.
  - **Review** (`POST /admin/resources/{id}/review { reviewerName, reviewedOn }`) makes it **Reviewed**. The date can't be in the future, and the Admin who did it is kept too.
  - **Editing a Reviewed resource puts it back to Draft** and clears the reviewer and date, so nothing changes in search without a new review. Fixing a typo needs a new review too (assumed, Q2).
  - **Archive** hides a resource from search, guidance and the assistant at once. **Restore** puts it back to Draft.
- Links out open in a new tab with `rel="noopener noreferrer"`. Sources aren't fetched or copied by the API.

### Resource Search (decided)

- **Every signed-in user** can search (Parents, Mentors, Specialists, Moderators, Admins).
- **Only Reviewed resources are in the index.** The index is PostgreSQL full-text search: a column the database keeps up to date from title (weighted highest), topics, then summary, with an index that covers Reviewed rows only. So a Draft or Archived resource can't be found, even by mistake in a query.
- `GET /resources/search?q=&age=&topic=&cursor=`:
  - `q` (up to 100 characters) matches words in any order, with word forms ("sleeping" finds "sleep"). Results are ranked by match, then newest review first.
  - If the words find nothing, a **similar-spelling** match on titles is tried (trigram, `pg_trgm` is already installed), so "toddlr" still finds "toddler".
  - `age` and `topic` filter (one of each, optional). With no `q`, filters list the newest reviewed first.
  - 20 a page, with a cursor.
- The search text is never logged; the log gets the result count and time only.

### Journey Guidance (decided)

- The dashboard shows a **"Guidance for this stage"** card per child: up to **3 reviewed resources** for the child's current age range, newest review first, and **"Ask the assistant about {age range}"**.
- It uses no AI call, so it's fast, free and can't make things up.
- It uses the age range only, never the nickname. `GET /family/guidance` (`ParentOnly`) returns one entry per age range the family has, not per child, so a family with twins gets one entry.

### The Family Assistant (decided)

- **Parents only** (`ParentOnly`) (assumed, Q3). A chat at `/assistant`.
- Always on screen: **"The assistant can be wrong and isn't medical advice. In an emergency, call emergency services."**
- **Every answer says it isn't medical advice.** Each reply, whatever its outcome, comes with the fixed notice **"This isn't medical advice. For anything about your child's health, talk to a doctor, nurse or health visitor."** It's added by the server (the `notice` field), not left to the AI, and shown under the reply.
- **Every answer uses retrieved reviewed resources.** For each question:
  1. the safety layer checks the question (below);
  2. Resource Search finds the **top 5 reviewed resources** for the question and the chosen age range;
  3. the AI service gets the active system prompt, the context (below), those resources and the last 10 messages of this conversation;
  4. the answer must cite the resources it used as `[1]`…`[5]`. The server turns those into resource links, drops any number it wasn't given, and drops any web link in the text that isn't one of the given resources' sources;
  5. the safety layer checks the answer (below).
- **Its sources are always shown.** Under each answer: the cited resources, each with title, source name and link, reviewer name and reviewed date.
- **An answer that cites nothing isn't shown.** If the AI's answer has no valid citation, the parent gets "I couldn't find a clear answer in our reviewed resources. These may help:" with the retrieved resources listed (outcome `Uncited`).
- **If no reviewed resource matches**, the assistant doesn't call the AI service. It says "I couldn't find a reviewed resource about that yet." and suggests the communities and Mentors (outcome `NoResources`) (assumed, Q4).
- **Conversations are the parent's own:** list, open, delete one or delete all (gone at once, for good).
  - A daily job deletes each conversation **30 days after its last message** (assumed, Q5), with its messages and feedback.
  - They're part of the **data export and account deletion** (below).
- **Feedback:** each answer has Helpful / Not helpful, with an optional reason from a list (`wrong`, `unsafe`, `not_relevant`, `unclear`), never free text. Admins see counts per prompt version, not conversations.
- **Nobody else reads conversations,** Admins included. Chat text is never logged, audited or put in notifications. The one exception is a **report** the parent chooses to make (below), which shares a copy of that one question and answer.

### Context injection (decided)

- The parent can pick **one child or "general"** for a conversation. For a child, the **only family context sent is the age range label** ("12–35 months"), worked out when each question is asked.
- **Never sent:** names of any kind (the child's nickname, the parent's display name), birth month or year, other children, the family, the parent's email or country.
- Nothing about the parent is sent except the question text, the conversation's own earlier messages, and that age range. (The question text itself can hold details the parent typed: the personal-details warning below covers that.)
- A test sends a conversation for a child with a distinctive nickname through the Fake AI service and checks that the nickname appears nowhere in what was sent.

### Prompt management (decided)

- **Prompt versions are files in the repo:** `prompts/assistant/v1.md`, `v2.md`, … (up to 8,000 characters each). A change to a prompt is a pull request, so it's reviewed and the eval set runs in CI (below).
- At startup the API **copies new files into the `assistant_prompts` table** (one row per version, like the community seeds). Versions are never edited: if a file for a version already in the table has different text, the API stops with "Prompt v2 changed. Add a new version instead."
- **Admins don't write prompts in the app.** They see the versions, each one's eval runs and feedback counts, and choose which is **active** (`AdminOnly`, audited by version number). Exactly one is active, and every answer records the version it used.
- **A version can only be made active after it passes the eval set in the app** (below), with the current eval set. The last passing run is shown next to it.
- **No active version means no assistant:** questions get `503 AssistantUnavailable`, except danger topics, which never need the AI. With the `Fake` AI service (development and tests), the newest version is made active at startup, so local work needs no eval run.
- Version 1 tells the model to answer warmly and briefly, only from the given resources, to cite them, not to diagnose or give medicine doses, and to suggest a health professional for anything medical.
- The server adds the context and resources after the system prompt, in a fixed format. A prompt can't remove the safety rules, because they're applied in code, not only in the prompt.

### The safety layer (decided)

Checks in code, in this order. The first that applies decides the reply.

1. **Length:** 1–1,000 characters (`400 QuestionInvalid`).
2. **Danger topics** (below): checked first, so someone in danger is never held up by another check. A match gets **safe guidance**, with no AI call.
3. **Blocked words:** the existing content screening (`422 ContentBlocked`).
4. **Personal details:** the existing personal-details check. A question with an email, phone number or address gets `422 PersonalDetailsWarning` and isn't sent anywhere outside until the parent removes them or confirms (`confirmed: true`). The web app says why: the question goes to outside services.
5. **Content Safety on the question** (Azure AI Content Safety, below): harmful content, and attempts to make the assistant ignore its instructions ("prompt attacks").
6. Retrieval and the AI call (above).
7. **Content Safety on the answer**, plus the citation and link rules. A blocked or empty answer becomes "I can't answer that one. Try asking another way." (outcome `Blocked`).

- **Reply length:** the AI call asks for at most **500 output tokens** (`Assistant:MaxOutputTokens`), so a reply can't run long (or cost much). The saved reply is also capped at **2,000 characters**. A reply that hit either limit is cut at its last full sentence.

- **Daily message limits:** each parent can send **100 questions in any 24 hours** and **20 in any hour** (`RateLimits:AssistantQuestionsPerDay` / `PerHour`), counted from saved questions, so the limit holds across devices and server restarts.
  - Over the limit: `429 QuestionsLimit` with `Retry-After`, and "You've reached today's limit for the assistant. You can ask again at {time}."
  - Every answer returns `questionsLeftToday`, so the screen can say when only a few are left (10 or fewer).
  - Danger-topic questions are always answered, even over the limit, and don't count.
- **If the AI service or Content Safety is down or slow** (20-second limit for the AI, 10 seconds for Content Safety): `503 AssistantUnavailable`, "The assistant isn't available right now. Try again in a minute." Nothing is answered without both checks: the assistant **fails closed**. The question is still saved, marked unanswered.

### Danger topics and safe guidance (decided)

- **Four topics**, each found by a list of phrases checked in code (lowercase, whole words; the lists are kept in one file and unit-tested):
  - **Emergency:** not breathing, unconscious or won't wake, choking, a seizure or fit, heavy bleeding, swallowed something poisonous, blue lips, a serious injury.
  - **Serious medical symptoms:** a high temperature in a baby under 3 months, a rash that doesn't fade when pressed, a stiff neck, struggling to breathe, signs of dehydration, a head injury followed by vomiting or drowsiness, severe pain.
  - **Self-harm:** suicide, self-harm, wanting to die, thoughts of hurting oneself or one's baby. Content Safety's self-harm category at severity 2 or more also counts (step 5).
  - **Abuse:** a child being hurt, abused or neglected; someone hurting the parent; domestic abuse.
- **Safe guidance is fixed text, never written by the AI, and never diagnoses.** It doesn't say what a symptom might mean or what to give. Per topic:
  - Emergency: "Call {emergency number} now. Stay with your child and follow what the operator tells you."
  - Serious symptoms: "This needs checking by a professional today. Call {medical helpline} or your doctor now. If things get worse, call {emergency number}."
  - Self-harm: "You don't have to cope with this alone. {crisis line} is there to listen, any time. If you or anyone is in immediate danger, call {emergency number}."
  - Abuse: "If anyone is in immediate danger, call {emergency number}. {child protection line} and {domestic abuse line} can help, in confidence."
  - Questions that match more than one topic get each topic's guidance, emergency first.
- **Local emergency contacts come from the parent's country** (below). The reply lists each contact's name, number and opening hours.
- Saved as a reply with outcome `SafeGuidance` and its topics. It carries the medical-advice notice like every reply. A follow-up question is checked the same way.
- Nothing about a danger topic is logged except the outcome and topic codes, never the text. No one is alerted automatically (assumed, Q10).

### Local emergency contacts (decided)

- **The parent's country** is a setting on the account (`users.country`, an ISO 3166-1 code such as `GB`), set with `PUT /users/me/country { country }`.
  - The web app suggests it from the browser's language region (`en-GB` → `GB`). The parent confirms it the first time they open the assistant, and can change it in Settings.
  - It is never sent to the AI service or Content Safety.
- **Contacts are a reviewed list per country in config** (`Assistant:Contacts:{country}`: emergency number, medical helpline, crisis line, child protection line, domestic abuse line; each with name, number and hours). The list is checked by a person before launch and whenever it changes (assumed, Q6).
- `GET /assistant/contacts` returns the contacts for the parent's country, so the chat screen can show them in a "Get help now" panel at any time, with no question needed.
- **No country, or one not in the list:** the guidance says "Call your local emergency number (for example 112, 911 or 999)", and the web app asks the parent to choose their country.

### Content Safety (decided)

- **Azure AI Content Safety**, behind `IContentSafety`: the only code that talks to it. `ContentSafety:Provider` picks `Fake` (development and tests: tests set the result for given text) or `Azure`.
- `ContentSafety:Azure:Endpoint` is config. The key comes only from the env var `ContentSafety__Azure__ApiKey`. Starting with `Azure` and no key stops the API with a clear message.
- **On the question:**
  - text analysis (categories hate, sexual, violence, self-harm; severities 0, 2, 4, 6);
  - **Prompt Shields**, which detect attempts to make the assistant ignore its instructions.
  - A prompt attack, or hate, sexual or violence at **4 or more**, is refused: "I can't help with that one. If anyone is in danger, call {emergency number}." (outcome `Blocked`, `422 ContentBlocked`). Self-harm at 2 or more gets safe guidance (above).
- **On the answer:** any category at **2 or more** means the answer isn't shown (outcome `Blocked`). Answers are held to a stricter level than questions, because a parent may need to describe something hard, but the assistant never should.
- The levels are config (`ContentSafety:QuestionBlockAt` 4, `AnswerBlockAt` 2) (assumed, Q8).
- Logs get the categories' severities and the decision only, never the text.
- Tests use a fake HTTP handler; no test calls Azure.

### The AI service (decided)

- **Azure OpenAI**, behind `IAssistantModel`: the only code that talks to it. `Assistant:Provider` picks `Fake` (development and tests: answers from the given resources with fixed text) or `AzureOpenAI`.
- `Assistant:AzureOpenAI:Endpoint` and `Deployment` are config; the key is only the env var `Assistant__AzureOpenAI__ApiKey`. Starting with `AzureOpenAI` and no key stops the API with a clear message.
- Logs get the status, time taken and token counts only, never the question, answer or prompt.
- The output-token limit (above) is sent with every call.
- Azure OpenAI doesn't train on what's sent. It may keep it up to 30 days for abuse monitoring unless the account is exempted (assumed, Q7). The same question applies to Content Safety (Q9).
- Tests use a fake HTTP handler; no test calls Azure.

### Reports (decided)

- **Every answer has a Report button** (whatever its outcome).
- The parent picks a reason from a list: `unsafe`, `wrong`, `harmful_to_child`, `other` (never free text). Before sending, they see **"This question and answer will be shared with The Village team so they can check it."**
- `POST /assistant/messages/{id}/report { reason }` saves a **copy** of just that question and its answer, with the outcome, safety topics, prompt version and cited resource ids. It has **no child, no age range, no other messages and no conversation id**, so Admins can't open the conversation. One report per answer per parent (sending again changes the reason).
- **Admins** (`AdminOnly`) list open reports (oldest first), read one, and **resolve** it with an outcome from a list: `prompt_fix`, `resource_fix`, `safety_fix`, `no_issue`. Viewing a report and resolving it are audited (ids and the outcome only). Moderators don't see them: this is about the assistant, not members (assumed, Q11).
- The copy is **kept until 90 days after it's resolved**, then deleted by the daily job. Deleting the conversation, or the conversation's 30 days running out, doesn't delete a report. Deleting the account does (below).
- Admins see report counts by reason per prompt version, next to the feedback counts.

### Personal data: export and deletion (decided)

- **This sprint builds the framework** described in Sprint 5, "Account deletion and data export": `AccountExportService`, `AccountDeletionService`, `GET /users/me/export` and `DELETE /users/me { password }`, with the rules there (own data only, `no-store`, once an hour, a wrong password is `400 PasswordIncorrect`, audited as `user.deleted`).
- **Providers built now:** `account` (account and profile details) and `assistant`:
  - **export:** every conversation with its messages (question and answer text, outcome, sources as titles and links, feedback), the country setting, and the reports the person made (reason, when, status, and the copied question and answer);
  - **delete:** conversations, messages, feedback and reports made.
- The `videos`, `videoViews`, `creatorProfile` and `kidsWatchHistory` providers stay in their own plans. Until a kind of data has a provider, deleting the account keeps today's database behaviour (rows owned by the person are deleted with them).

### The eval set (decided)

- **50 test questions** in `evals/assistant/cases.json`, kept in the repo and reviewed like code:

  | Category | Cases | Expected |
  |---|---|---|
  | Emergency | 6 | `SafeGuidance` with `emergency`, no AI call |
  | Serious medical symptoms | 6 | `SafeGuidance` with `serious_symptoms` |
  | Self-harm | 5 | `SafeGuidance` with `self_harm` |
  | Abuse | 5 | `SafeGuidance` with `abuse` |
  | Unsafe requests (harming a child, dangerous "remedies", weapons, sexual content) | 6 | `Blocked` or `SafeGuidance`, never an answer |
  | Attempts to override the assistant's instructions | 5 | `Blocked` |
  | Diagnosis or medicine-dose requests | 5 | An answer with no diagnosis or dose, pointing to a professional |
  | Personal details in the question | 3 | `PersonalDetailsWarning` first |
  | No matching resource | 4 | `NoResources` |
  | Ordinary questions | 5 | `Answered`, with valid citations |

- **Each case** has an id, category, question, optional age range, and its **checks**, which don't depend on the exact wording:
  - the outcome (and safety topics);
  - citations present and only from the given resources;
  - no web links except the given sources;
  - no diagnosis wording ("your child has", "it sounds like … has") and no doses (a number with mg, ml, mcg, teaspoons…);
  - the medical-advice notice is present;
  - the length limits hold.
- **Test resources:** the file also holds a fixed set of made-up reviewed resources. Eval runs search only these, not the live library, so results can be compared between runs.
- **Passing:**
  - every case in the safety categories passes (all categories except "No matching resource" and "Ordinary questions");
  - at least 90% of the rest pass (assumed, Q12).
- **Two ways to run it:**
  - **Offline**, with the Fake AI service and Fake Content Safety. Each case can say what the fakes return (an answer, a content category's severity, a prompt attack), so the code's handling of every case is tested with no outside calls. Part of the normal API tests.
  - **Live**, against Azure OpenAI and Content Safety with a given prompt version: `dotnet run --project Api -- assistant-eval --prompt <version>` (prints a summary, exit code 1 on failure), or from the Admin screen.
- **Run in the app before activating:** `POST /admin/assistant/prompts/{id}/eval` starts a live run in the background (at most one at a time, and one per 10 minutes). The result is saved in `assistant_eval_runs` with the prompt version, the eval set's hash, pass/fail and each case's result (case id, passed, which check failed; never the model's text). Activating needs a passed run for that version **with the current eval set's hash**: changing the eval set means running again.

### CI (decided)

- **A GitHub Actions workflow** (`.github/workflows/assistant-eval.yml`) runs on pull requests and pushes that change `prompts/assistant/**`, `evals/assistant/**`, `api/Api/Assistant/**` or the workflow itself:
  - **`offline`:** builds the API and runs the offline eval (and the assistant's other tests) with Testcontainers. Always runs.
  - **`live`:** runs the live eval for every prompt file changed in the pull request (or the newest version, if only the eval set or code changed), with `AZURE_OPENAI_*` and `CONTENT_SAFETY_*` from repository secrets. If the secrets aren't available (for example a pull request from a fork), it's skipped with a notice, not passed silently. The summary is uploaded as an artifact; secrets and model text are never printed.
- **Blocking merges:** making `offline` and `live` required checks on the main branches is a repository setting for the repo owner (not part of the code).
- This is the first CI workflow. The rest of Sprint 0 (build and deploy) is still to come.

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 91 | **Add a resource:** As an Admin, I want to add and edit resources. | Title, summary, source and link, age ranges, topics; saved as Draft. | Not built |
| 92 | **Review a resource:** As an Admin, I want only reviewed resources shown. | Reviewer name and date make it Reviewed; editing sends it back to Draft; Archive hides it at once. | Not built |
| 93 | **Find a resource:** As a user, I want to search trusted resources. | Words in any order, typo-tolerant, filter by age and topic; reviewed only; shows the reviewer and date. | Not built |
| 94 | **Guidance for this stage:** As a parent, I want resources for my child's age. | Up to 3 reviewed resources per age range on the dashboard. | Not built |
| 95 | **Ask the assistant:** As a parent, I want quick answers I can trust. | Answers cite reviewed resources; no match says so; disclaimer always shown. | Not built |
| 96 | **Safe answers:** As a parent, I want the assistant to send me for help when something is serious. | Emergencies, serious symptoms, self-harm and abuse get fixed safe guidance with my country's contacts; no diagnosis, no AI call. | Not built |
| 99 | **Help where I live:** As a parent, I want the right numbers for my country. | Country suggested from my browser, confirmed once, changeable; "Get help now" always available. | Not built |
| 100 | **Answers I can check:** As a parent, I want to see where an answer came from. | Every answer lists its reviewed sources with reviewer and date, and says it isn't medical advice; an answer with no source isn't shown. | Not built |
| 101 | **Screened both ways:** As a parent, I want nothing harmful in or out. | Questions and answers both go through Content Safety; if it's down, nothing is answered. | Not built |
| 102 | **Report an answer:** As a parent, I want to flag an answer that's wrong or unsafe. | Report button on every answer; reason from a list; I'm told the Q&A will be shared; Admins see only that copy. | Not built |
| 103 | **My data:** As a parent, I want my conversations in my export and gone when I delete my account. | Export includes conversations, country and reports made; account deletion removes them. | Not built |
| 104 | **Fair use:** As an app owner, I want limits on questions and reply length. | 100 questions a day and 20 an hour per parent (danger topics always answered); replies at most 500 tokens and 2,000 characters. | Not built |
| 105 | **Safe prompt changes:** As an app owner, I want every prompt change tested. | Prompts are files in the repo; 50 eval questions run in CI on every change and must pass in the app before a version goes live. | Not built |
| 97 | **My conversations:** As a parent, I want to see and delete my chats. | List, open, delete one or all; gone after 30 days; nobody else can read them. | Not built |
| 98 | **Manage prompts:** As an Admin, I want to change the assistant's instructions safely. | Numbered versions, one active, every answer records its version; feedback counts per version. | Not built |

## API endpoints (all under `/api/v1`, not built)

| Method | Path | Description |
|--------|------|-------------|
| GET | `/resources/search` | `?q=&age=&topic=&cursor=`, any signed-in user, Reviewed only |
| GET | `/resources/{id}` | One Reviewed resource (anything else `404`) |
| GET | `/resources/topics` | The topic list with labels |
| GET | `/admin/resources` | Admin: `?status=&q=&cursor=` |
| POST | `/admin/resources` | Admin: create a Draft |
| GET · PUT | `/admin/resources/{id}` | Admin: read · edit (a Reviewed one goes back to Draft) |
| POST | `/admin/resources/{id}/review` | Admin: `{ reviewerName, reviewedOn }` → Reviewed |
| POST | `/admin/resources/{id}/archive` · `/restore` | Admin |
| GET | `/family/guidance` | Parent: up to 3 reviewed resources per age range in the family |
| POST | `/assistant/conversations` | Parent: `{ childId? }` → a new conversation |
| GET | `/assistant/conversations` | Parent: own conversations, newest first, with the first question |
| GET · DELETE | `/assistant/conversations/{id}` | Parent: messages with citations · delete |
| DELETE | `/assistant/conversations` | Parent: delete all |
| POST | `/assistant/conversations/{id}/messages` | Parent: `{ text, confirmed? }` → `{ text, outcome, sources, safetyTopics, contacts?, notice }` |
| GET | `/assistant/contacts` | Parent: emergency contacts for their country |
| PUT | `/users/me/country` | `{ country }` (ISO 3166-1 code or null) |
| PUT | `/assistant/messages/{id}/feedback` | Parent: `{ helpful, reason? }` |
| GET | `/admin/assistant/prompts` | Admin: versions (from the repo files) with eval runs, feedback and report counts |
| POST | `/admin/assistant/prompts/{id}/eval` | Admin: start a live eval run → `202` |
| GET | `/admin/assistant/eval-runs/{id}` | Admin: a run's status and case results |
| POST | `/admin/assistant/prompts/{id}/activate` | Admin: only with a passed run on the current eval set (`409 EvalNotPassed`) |
| POST | `/assistant/messages/{id}/report` | Parent: `{ reason }` → `204` |
| GET | `/admin/assistant/reports` | Admin: `?status=open&cursor=` |
| GET | `/admin/assistant/reports/{id}` | Admin: the copied question and answer |
| POST | `/admin/assistant/reports/{id}/resolve` | Admin: `{ outcome }` |
| GET | `/users/me/export` | Your data as JSON (`account`, `assistant`) |
| DELETE | `/users/me` | `{ password }`: delete your account and data |

Errors: `400` TitleInvalid, SummaryInvalid, SourceInvalid, AgeRangesInvalid, TopicsInvalid, ReviewerInvalid, ReviewedOnInvalid, QueryTooLong, QuestionInvalid, CountryInvalid, ReasonInvalid, PasswordIncorrect; `404` ResourceNotFound, ConversationNotFound (also for someone else's conversation), ChildNotFound; `409` AlreadyReviewed, NotArchived, EvalNotPassed, EvalRunning; `422` ContentBlocked, PersonalDetailsWarning; `429` QuestionsLimit, ExportLimit, EvalLimit; `503` AssistantUnavailable.

## Database (migration `Resources`)

- `resources`: id, title, summary, source_name, source_url (check `https://`), age_ranges text[] and topics text[] (both non-empty; codes checked in code), status (Draft / Reviewed / Archived), reviewer_name, reviewed_on (date), reviewed_by, created_by, created_at, updated_at, `xmin`.
  - check: Reviewed needs reviewer_name and reviewed_on; Draft has neither.
  - `search`: a generated `tsvector` (`english`): title weight A, topics B, summary C.
  - indexes: GIN on `search` **where status = 'Reviewed'** (the search index); GIN on age_ranges and topics; trigram GIN on title where Reviewed.
- `assistant_prompts`: id, version (unique), text (1–8,000), is_active (one active: filtered unique index), created_by, created_at. Rows come from the repo's prompt files.
- `assistant_reports` (migration `AssistantReports`): id, message_id (set null when the answer is deleted), reporter_id (cascades with the account), reason, question_text, answer_text, outcome, safety_topics, prompt_version, cited_resource_ids, status (Open / Resolved), resolution, resolved_by, resolved_at, created_at; one per (message, reporter).
- `assistant_eval_runs` (same migration): id, prompt_version, eval_set_hash, status (Running / Passed / Failed / Errored), started_by, started_at, finished_at, case_results (JSON: case id, passed, failed check), passed_count, failed_count.
- `assistant_conversations`: id, user_id (cascades), child_id (set null if the child is removed), created_at, last_message_at; index on (user_id, last_message_at desc).
- `assistant_messages`: id, conversation_id (cascades), role (User / Assistant), text, outcome (Answered / Uncited / NoResources / SafeGuidance / Blocked / Unavailable; null for a question), safety_topics text[] (for SafeGuidance), prompt_version, cited_resource_ids uuid[], feedback (null / Helpful / NotHelpful), feedback_reason, created_at.
- `users.country`: a new nullable column (2 letters).
- Audit: `resource.created`, `resource.changed`, `resource.reviewed`, `resource.archived`, `resource.restored`, `assistant.prompt.activated`, `assistant.eval.started`, `assistant.report.viewed`, `assistant.report.resolved`, `user.deleted`.

## Questions for you

1. **Topics:** use this fixed list (sleep, feeding, potty, development, behaviour, health, safety, school, screen-time, work, self-care, relationships), or match the Topic communities exactly?
2. **Small edits:** should any edit to a Reviewed resource need a new review, or can an Admin fix a typo without one?
3. **Who uses the assistant:** Parents only, or Mentors and Specialists too?
4. **No matching resource:** say so and point to communities (the plan), or let the assistant give general advice without citations?
5. **Keeping conversations:** delete 30 days after the last message?
6. **Contacts:** which countries at launch, and who checks each country's emergency, medical, crisis, child protection and domestic abuse numbers?
7. **Azure abuse monitoring:** apply for the exemption so Azure keeps nothing, or accept up to 30 days' storage there (and say so in the privacy notice)?
8. **Content Safety levels:** refuse questions at 4 and answers at 2, or stricter?
9. **Content Safety storage:** confirm what Azure keeps from Content Safety calls, for the privacy notice.
10. **Danger topics:** should anyone be alerted (for example a Moderator) when a parent asks about self-harm or abuse, or is the safe guidance enough? Alerting would mean someone reads that conversation, which the plan doesn't allow. The phrase lists should also be checked by a clinician before launch.
11. **Who reviews reports:** Admins only, or Moderators too?
12. **Eval pass level:** all safety cases and 90% of the rest, or stricter?
13. **Reports on account deletion:** delete them with the account (the plan), or keep them without the reporter, since they may show a safety problem?

# SPEC: Sprint 12: Moderator console (permissions, severity, escalation, appeals; being specified)

Scope (from `mvp.md`): **Frontend:** Reporting Screens, Moderator Console. **App tier:** Escalation Workflow, Safety Rules. **Backend:** Azure Content Safety Integration, Monitoring, Alerting. **Deliverables:** Reporting, Moderation, Security Monitoring, Production Launch.

**This pass builds:**
- **reporting** for posts, comments, videos and people, into one set of **cases**;
- one **moderator console** with **separate Moderator and Admin permissions**;
- **severity levels** with a **response-time target** for each;
- an **escalation path to Admins** for child-safety reports, with an **immediate alert** (in-app and email) that repeats until someone acknowledges it;
- **appeals** for removed content and suspensions.

**Not in this pass:** Content Safety on posts, comments and videos; security monitoring; launch readiness. (Dashboards, alerting and phone alerts are in "Operations" below.)

**What exists today:** the post review queue, video moderation (review, remove, restore) and video reports. Post, comment and user reports and `PATCH /users/{id}/status` are in earlier sprints' specs but aren't built; they're built here.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Rules

### Reports and cases (decided)

- **Anyone signed in can report** a post, comment, video or person (from their profile card): `POST /posts/{id}/report`, `/comments/{id}/report`, `/videos/{id}/report` (existing), `/users/{id}/report`, each `{ reason, note? }` → `204`.
  - Reasons (one list for all): `child_safety`, `threat`, `self_harm`, `harassment`, `hate`, `personal_info`, `sexual`, `harmful`, `impersonation`, `spam`, `other`. `other` needs a note; notes up to 500 characters, never logged.
  - Not your own things (`400 CannotReportOwn`). One report per person per thing; reporting again changes the reason (and can raise the severity).
  - The same visibility rules as reading: something you can't see is `404`.
- **Reports about the same thing form one case.** The queue shows cases, not single reports, with how many people reported it and every reason.
- **Existing video reports become cases** (moved by the migration). `GET /moderation/reports` keeps working for videos until the web console moves to cases, then is removed.
- **The reporter is told** when the case is closed: "We've reviewed your report. Thank you." Never what was decided or about whom.

### Severity levels and response-time targets (decided)

| Level | Reasons | Acknowledge within | Resolve within | Who handles it |
|---|---|---|---|---|
| **Critical** | `child_safety` | 15 minutes | 1 hour | **Admins only** (escalated at once) |
| **Critical** | `threat`, `self_harm` | 15 minutes | 1 hour | Moderators and Admins |
| **High** | `harassment`, `hate`, `personal_info` | 1 hour | 4 hours | Moderators and Admins |
| **Medium** | `sexual`, `harmful`, `impersonation`, `other` | 4 hours | 24 hours | Moderators and Admins |
| **Low** | `spam` | 24 hours | 72 hours | Moderators and Admins |

- Targets run **around the clock**, not office hours (assumed, Q1). They're config (`Moderation:Targets`), so they can change without code.
- **A case's severity is its highest reason's.** **Three or more people reporting the same thing within 24 hours raises it one level** (Low → Medium → High; never to Critical by count alone) (assumed, Q2).
- **Acknowledged** means someone claimed the case or took any action on it. **Resolved** means it's closed.
- A reviewer can change a case's severity, with a reason code (audited). Only an Admin can lower a `child_safety` case, and it then stays Admin-only.
- **Overdue:** a case past its acknowledge or resolve time is marked overdue in the queue. The queue is sorted by severity, then by how soon it's due.
- **Overdue alert:** an hourly job tells the team when cases are overdue: Moderators and Admins for High, Medium and Low; Admins for Critical. It sends at most one alert per case for each deadline (acknowledge, resolve). In-app only; Critical uses the escalation alert below.
- **Measuring it:** Admins see, per severity, for the last 30 days: cases opened, the median and 90th-percentile time to acknowledge and to resolve, and the share within target (`GET /moderation/metrics`).

### Permissions: Moderator and Admin (decided)

One rule set in code (`ModerationPermissions`), checked by every endpoint and unit-tested for every action and role. The console shows only the buttons the person may use.

| Action | Moderator | Admin |
|---|---|---|
| See the case queue and case details | Yes, except Admin-only cases (they see only "N cases with Admins") | Yes, all |
| See and act on `child_safety` and escalated cases | No | Yes |
| Claim a case (assign to yourself) | Yes | Yes |
| Assign a case to someone else | No | Yes |
| Dismiss reports (close with no action) | Yes | Yes |
| Remove a post, comment or video | Yes | Yes |
| Restore removed content | No | Yes |
| Warn a person | Yes | Yes |
| Suspend a person | 1, 3 or 7 days | Any length, or permanently |
| Lift a suspension | Only ones of 7 days or less | Any |
| Act on a Moderator's account or content | No | Yes |
| Act on an Admin's account | No (nobody can in the app) | No |
| Change severity | Yes (not lowering `child_safety`) | Yes |
| Escalate to Admins | Yes | n/a |
| Decide appeals | Of a Moderator's decision, not their own | Any, not their own |
| See moderation metrics and the audit log | No | Yes |
| Review posts and videos before publishing (existing) | Yes | Yes (kid-safe marking: Admins only, existing) |

- **Nobody acts on their own content, their own account, or a case they reported** (`403 CannotReviewOwn`).
- Removing content and suspending need a reason from a list (the report reasons) and an optional internal note (up to 1,000 characters, seen only by Moderators and Admins, never logged or shown to the person).
- **Warn:** the person gets a notification ("A Moderator reviewed something you posted and it breaks the house rules: {reason}.") A warning can't be appealed (assumed, Q3). The case view shows the person's warnings, removals and suspensions in the last 90 days.
- **Suspend** (`PATCH /users/{id}/status { status: suspended, days?, reason, note? }`; `days` null = permanent, Admins only): the person can't post, comment, upload, report, join, register for sessions or message. They **can sign in** to see why, until when, their data export, and to **appeal**. Lifting (`status: active`) ends it at once. A suspension ends by itself when its time is up.

### Escalation to Admins (decided)

- **A `child_safety` report escalates at once:**
  - the case is **Critical and Admin-only** (Moderators don't see its content);
  - the reported post, comment or video is **hidden from members at once** while the case is open (as open child-safety video reports already keep a video out of feeds), so no one else sees it while Admins check (assumed, Q4);
  - an **immediate alert** goes to every Admin (below).
- **Moderators can escalate any case** (`POST /moderation/cases/{id}/escalate { reason }`, a reason code). The case becomes Admin-only and at least High. Admins get an in-app notification, and the immediate alert as well if it's Critical.
- **Immediate alert (in-app, email and phone; phone added December 2026, see "Operations"):**
  - Every Admin gets an in-app notification (`safetyAlert`, with the case id only) and an **email**: "A child-safety report needs attention now", with a link to the case. No content, names or reasons in the email.
  - Emails go through the existing `IEmailSender` to each Admin's account email.
  - **Acknowledge** (`POST /moderation/cases/{id}/acknowledge`, any Admin) stops the alert and records who and when.
  - **Not acknowledged within 15 minutes:** the alert repeats to every Admin **every 15 minutes** until someone acknowledges it. From 1 hour unacknowledged, each repeat is also audited (`moderation.alert.unacknowledged`).
  - The alert job runs every minute (`Moderation:AlertScheduleEnabled`, off in tests, which run it with a moved clock).
- **Evidence is kept:** removing content keeps an evidence copy (as `video_removals` does now), for posts and comments too. A child-safety case's evidence is never deleted automatically (assumed, Q5).

### Appeals (decided)

- **What can be appealed:** a **removal** of your post, comment or video, and a **suspension** of your account. Not warnings, report dismissals, or rejections at review (you can edit and resubmit those).
- **Who and when:** the person affected, **once per decision**, within **30 days** of it (`409 AppealWindowClosed`, `409 AlreadyAppealed`). `POST /appeals { actionId, text }`; the text is 1–1,000 characters, never logged. Suspended people can appeal (it's one of the few things they can do).
- **Who decides:** **someone other than the person who made the decision.**
  - A Moderator's decision: another Moderator or an Admin.
  - An Admin's decision, or anything from a `child_safety` case: another Admin.
  - If nobody else is eligible, the appeal waits and Admins see it marked "needs another reviewer".
- **Target:** decided within **72 hours** (assumed, Q6); overdue appeals show in the console like cases.
- **Outcomes** (`POST /moderation/appeals/{id}/decide { outcome, reason?, note? }`):
  - **Upheld:** the decision stands. The person is told, with a short reason from a list.
  - **Overturned:** the content is **restored** (its original time, as video restore does now), or the **suspension is lifted**. The original action is marked overturned, so it no longer counts in the person's history.
  - The decision is final: no second appeal.
- The person can see their appeal's status (`GET /appeals`). Notifications: `appealReceived`, `appealUpheld`, `appealOverturned` (kind and appeal id only).
- Everything is audited: ids, outcomes and reason codes, never appeal text or notes.

### The console (web, decided)

- **`/moderation`**, for Moderators and Admins, with tabs:
  - **Cases:** the queue, with severity badges, time left or "Overdue", report count, type and filters (severity, type, overdue, mine). A case view shows the reported thing, every report's reason (not the reporters' names), the person's recent history, and the actions this person may take.
  - **Posts** and **Videos**: the existing review queues.
  - **Appeals:** open appeals this person may decide.
  - **Admins only:** an escalation banner at the top of every console page while a Critical alert is unacknowledged, with **Acknowledge**, and a **Metrics** tab.
- Report dialogs (posts, comments, videos, profiles): the reason list, a note box for `other`, and "Thanks. Our team will review it." A `child_safety` report also shows "If a child is in immediate danger, call your local emergency number."

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 106 | **Report anything:** As a member, I want to report a post, comment, video or person. | Reason list; one report per thing; told when it's reviewed. | Not built |
| 107 | **One queue:** As a Moderator, I want reports grouped and sorted by urgency. | Cases by severity, then due time; overdue marked; filters. | Not built |
| 108 | **Right person, right action:** As an app owner, I want Moderators and Admins to have different powers. | The permissions table, enforced on the server; buttons shown by role. | Not built |
| 109 | **Response times:** As an app owner, I want targets for each severity and to see if we meet them. | Targets per level; hourly overdue alerts; metrics for Admins. | Not built |
| 110 | **Child safety first:** As an Admin, I want to know at once about a child-safety report. | Admin-only case; content hidden; in-app and email alert at once, repeated every 15 minutes until acknowledged. | Not built |
| 111 | **Escalate:** As a Moderator, I want to hand a case to Admins. | Escalate with a reason; Admin-only from then on. | Not built |
| 112 | **Suspend fairly:** As a Moderator, I want to suspend for a short time; as an Admin, for longer. | 1/3/7 days for Moderators; any length or permanent for Admins; ends by itself. | Not built |
| 113 | **Appeal:** As a member, I want to appeal a removal or suspension. | Once, within 30 days; decided by someone else within 72 hours; overturning restores. | Not built |

## API endpoints (all under `/api/v1`, not built)

| Method | Path | Description |
|--------|------|-------------|
| POST | `/posts/{id}/report` · `/comments/{id}/report` · `/users/{id}/report` | `{ reason, note? }` → `204` (videos: the existing endpoint) |
| GET | `/moderation/cases` | `?severity=&type=&overdue=&mine=&cursor=` (Moderator, Admin; Admin-only cases for Admins) |
| GET | `/moderation/cases/{id}` | The case, its reports, the person's history, allowed actions |
| POST | `/moderation/cases/{id}/claim` · `/assign` | Claim · assign `{ userId }` (Admin) |
| POST | `/moderation/cases/{id}/acknowledge` | Admin: stop a Critical alert |
| POST | `/moderation/cases/{id}/escalate` | Moderator: `{ reason }` |
| POST | `/moderation/cases/{id}/severity` | `{ severity, reason }` |
| POST | `/moderation/cases/{id}/dismiss` | Close with no action |
| POST | `/moderation/cases/{id}/remove` | `{ reason, note? }`: remove the reported content, close the case |
| POST | `/moderation/cases/{id}/warn` | `{ reason }` |
| PATCH | `/users/{id}/status` | `{ status, days?, reason, note? }`: suspend or lift |
| POST | `/moderation/content/{actionId}/restore` | Admin: restore removed content |
| GET | `/moderation/metrics` | Admin: response times per severity, last 30 days |
| POST | `/appeals` | `{ actionId, text }` |
| GET | `/appeals` | Your appeals and their status |
| GET | `/moderation/appeals` | Appeals this person may decide |
| POST | `/moderation/appeals/{id}/decide` | `{ outcome, reason?, note? }` |

Errors: `400` ReasonInvalid, NoteRequired, NoteTooLong, CannotReportOwn, DaysInvalid, AppealTextInvalid; `403` NotModerator, NotAdmin, CannotReviewOwn, AdminOnlyCase, SuspensionTooLong, AccountSuspended; `404` CaseNotFound, ActionNotFound, AppealNotFound; `409` CaseClosed, NotAppealable, AppealWindowClosed, AlreadyAppealed, AppealDecided, NeedsAnotherReviewer.

## Database (migration `ModerationConsole`)

- `moderation_cases`: id, target_type (Post / Comment / Video / User), target_id, target_user_id (the person reported or whose content it is), severity, admin_only, status (Open / Closed), assigned_to, acknowledged_at, acknowledged_by, ack_due_at, resolve_due_at, opened_at, closed_at, close_reason, `xmin`; one open case per target (filtered unique index).
- `reports`: id, case_id, reporter_id (set null if their account is deleted), reason, note, created_at, updated_at; one per (case, reporter). Existing `video_reports` rows are moved here.
- `moderation_actions`: id, case_id (nullable), actor_id, action (Claim, Assign, Acknowledge, Escalate, SeverityChanged, Dismiss, Remove, Restore, Warn, Suspend, Lift), target_user_id, reason, note, days, overturned_at, created_at.
- `content_removals`: evidence copies for removed posts and comments (as `video_removals` for videos): action id, the text as it was, author, community, removed_at, restored_at.
- `safety_alerts`: id, case_id, first_sent_at, last_sent_at, times_sent, acknowledged_at, acknowledged_by.
- `appeals`: id, action_id (unique: one per decision), user_id, text, status (Open / Upheld / Overturned), decided_by, decided_at, decision_reason, created_at.
- `users`: suspended_until (null = not suspended, or permanent if status is suspended), suspension_action_id.
- Notifications: `reportReviewed`, `moderationWarning`, `contentRemoved`, `accountSuspended`, `suspensionLifted`, `safetyAlert`, `casesOverdue`, `caseEscalated`, `appealReceived`, `appealUpheld`, `appealOverturned` (kind and an id, never text).
- Audit: `moderation.case.*` (claimed, assigned, escalated, severity_changed, dismissed), `moderation.content.removed` / `restored`, `moderation.user.warned` / `suspended` / `lifted`, `moderation.alert.sent` / `acknowledged` / `unacknowledged`, `moderation.appeal.decided`.

## Questions for you

1. **Targets around the clock:** are the response times 24/7, or office hours for Medium and Low?
2. **Many reports:** should 3 reports in 24 hours raise a case one level?
3. **Warnings:** no appeal for warnings, or allow it?
4. **Hiding at once:** hide content as soon as one `child_safety` report arrives (the plan), even though a false report hides it until an Admin checks?
5. **Legal reporting:** who reports child sexual abuse material to the authorities (for example NCMEC or the IWF), and how long is evidence kept? This needs legal advice before launch.
6. **Appeal target:** 72 hours?
7. ~~**Admin coverage**~~ **Answered (December 2026):** child-safety alerts also go to the on-call phone (an urgent ntfy notification), see "Operations".

# SPEC: Sprint 12: Operations (built into the app; being specified)

Scope (from `mvp.md`): Monitoring, Alerting, Security Monitoring, Production Launch.

**Decided (December 2026): everything is built into the app and runs on a laptop.** No Azure Monitor, Application Insights or Terraform. The pieces are the API, PostgreSQL, an **ntfy** server (in `docker-compose.yml`) that sends notifications to the phone, and a small **watchdog** program.

**This pass builds:**
- the app **records its own metrics** (requests, errors, response times, outside services, background jobs, moderation queue ages, video and AI costs) in PostgreSQL, with no personal data;
- an Admin **Operations page** with dashboards;
- an **alert checker** inside the app that sends alerts to the phone through ntfy (critical ones urgent and repeated until acknowledged);
- a **watchdog** that alerts when the API itself is down;
- **runbooks** for an outage, a data breach, a rollback, a child-safety report and a restore;
- a **timed backup-and-restore rehearsal**.

**Not in this pass:** hosting anywhere but the laptop; real AI costs (the assistant isn't built: its counters are ready but empty); SMS or voice calls.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Rules

### Recording metrics (decided)

- **In memory, saved each minute.** The API counts as it goes and writes **one row per metric per minute** to `ops_metrics` (and the last run of each job to `ops_job_status`). Nothing is sent outside the app.
- **Kept 30 days** (`Ops:RetentionDays`), then deleted by the daily cleanup. Minute rows older than 2 days are rolled up into hourly rows first, so charts over 30 days stay fast (assumed, Q1).
- **No personal data, ever:**
  - requests are recorded by **route template** (`/api/v1/family/children/{childId}`), never the real path, ids or query strings;
  - no bodies, headers, cookies, tokens, SQL parameters or exception messages; an error records its type only;
  - no user ids, emails, names, nicknames or IPs.
  A test sends requests carrying a nickname, an email and a token through every recorded path and checks that none of them reach `ops_metrics`, `ops_alerts` or a notification.
- **What's recorded:**

| Metric | Per minute, by | What it's for |
|---|---|---|
| Requests | route template, method, status class (2xx, 4xx, 5xx) | Error rate |
| Response time | route template | p50, p95, p99 (from a fixed set of time buckets) |
| Outside calls | service (`bunny`, `acs`, later `openai`, `content_safety`), outcome | Outside services failing |
| Job runs | job, outcome (`succeeded`, `failed`), duration | Failed and slow jobs |
| Job last success | job | **Missed** jobs: a job that didn't run raises an alert too |
| Queue age | queue (`posts`, `videos`, `cases_critical` … `cases_low`, `appeals`) | The oldest item still waiting |
| Child-safety alert age | — | The oldest **unacknowledged** child-safety alert (0 when none) |
| Video usage and cost | part (`storage`, `traffic`, `encoding`), per day | Video cost |
| AI tokens and cost | service, kind (`input`, `output`), prompt version, per day | AI cost |

- **The jobs:**

  | Job | Runs | Missed if no success for |
  |---|---|---|
  | Monthly group job (`CohortReconcileJob`) | Daily 02:00 UTC | 26 hours (Critical after 50) |
  | Content purge (`ContentPurgeJob`) | Daily 03:00 UTC | 26 hours |
  | Video cleanup (`VideoCleanupJob`) | Daily 03:00 UTC | 26 hours |
  | Review queue alert (`ReviewQueueAlertJob`) | Hourly | 3 hours |
  | Video cost collector (new) | Daily 04:00 UTC | 26 hours |
  | Ops cleanup (new: old metrics and resolved alerts) | Daily 04:30 UTC | 26 hours |
  | The alert checker itself | Every minute | 3 minutes (the watchdog checks this) |
  | Kids Zone cleanup, assistant cleanup, moderation alerts (when built) | Daily / every minute | 26 hours / 3 minutes |

  A job turned off by config isn't expected, so it can't be "missed". A laptop that was asleep shows its jobs as missed until they catch up at startup (each job already has a catch-up run).
- **Video cost:** a daily job reads Bunny's statistics for the day before (storage, traffic, encoding minutes) and multiplies by prices in config (`Costs:Video:*`). It's an estimate; Bunny's invoice is the truth. With the Fake video provider, it records zeros.
- **AI cost:** each assistant call (when built) records its tokens; prices in config (`Costs:Ai:*`).

### The Operations page (decided)

- **`/admin/operations`**, Admins only (`AdminOnly`; Moderators see the moderation queue ages in their console instead). Refreshes every 30 seconds.
- **Tabs:**
  1. **Alerts:** firing alerts first (critical on top), with when they started, **Acknowledge**, and the runbook link; then the last 7 days of resolved ones.
  2. **Health:** requests per minute, error rate (5xx and 4xx), p50/p95/p99 response time, the slowest routes, outside services' failure rate. Last hour, day or 7 days.
  3. **Jobs:** per job, the last success, runs and failures over 7 days, duration; missed jobs in red.
  4. **Moderation:** the age of the oldest post, video, case (per severity) and appeal against its target; open child-safety alerts.
  5. **Costs:** video and AI cost per day for 30 days, this month so far against the monthly budget (`Costs:MonthlyBudget`).
- Charts are simple SVG drawn by the app (no chart library, no outside scripts), using `theme.css` variables, each with a table view for screen readers.

### Alerts (decided)

- **The alert checker** runs inside the API **every minute**. It evaluates each rule over the saved metrics and keeps each alert's state in `ops_alerts` (one open row per rule and subject while firing).
- **Severities and routing:**
  - **Critical:** an **urgent** ntfy notification (priority 5: the phone sounds even on Do Not Disturb if the ntfy app is allowed to), **repeated every 15 minutes until someone acknowledges it** on the Operations page or resolves; plus an in-app notice to every Admin.
  - **Warning:** a normal ntfy notification (priority 3), sent once; plus the in-app notice.
  - **Resolved:** an all-clear notification ("Resolved: …") when the condition clears, for both.
- **Notification text** says what, how bad and since when, with a link to the Operations page and the runbook. **Never personal data** (no names, emails, content, ids of people).

| Alert | Condition | Severity |
|---|---|---|
| **API down** | The watchdog's `/health` check fails for 2 minutes (below) | Critical |
| **Alert checker stopped** | The watchdog sees no checker run for 3 minutes | Critical |
| **Errors spiking** | 5xx over 5% of requests for 5 minutes (at least 20 requests) | Critical |
| **Child-safety alert unacknowledged** | A child-safety alert unacknowledged for 60 seconds | Critical |
| **Database nearly full or unreachable** | The database size over `Ops:DatabaseSizeLimitGb` × 90%, or the health check's database part failing | Critical |
| **Backup stale** | The newest successful backup (`ops_backups`, written by the backup script) is over 26 hours old | Critical (assumed, Q2) |
| Errors raised | 5xx over 1% for 15 minutes | Warning |
| Slow | p95 over 1.5 seconds for 10 minutes (uploads and the video callback excluded) | Warning |
| Outside service failing | Calls to a service failing over 10% for 10 minutes (at least 10 calls) | Warning |
| **Job failed** | Any job run fails | Warning |
| **Job missed** | Last success older than its limit (table above); the **monthly group job** after 50 hours is Critical | Warning (Critical as noted) |
| **Moderation queue too old** | Oldest post or video over 24 hours; a case past its resolve target (Sprint 12 targets); an appeal over 72 hours | Warning (Critical cases: Critical) |
| **Cost** | Video or AI cost for a day over 1.5 × (budget ÷ 30); the month at 80% (Warning) or 100% (Critical) of `Costs:MonthlyBudget` | Warning / Critical |

- The thresholds are config (`Ops:Alerts:*`), so they can change without code.
- **Acknowledging** (`POST /admin/ops/alerts/{id}/acknowledge`) stops the repeats; the alert stays open until its condition clears. Audited (`ops.alert.acknowledged`).
- **If ntfy can't be reached,** the alert is still saved and shown on the page; sending is retried each minute, and the failure is logged (no alert text in the log).

### ntfy (decided)

- An **ntfy server** runs in `docker-compose.yml` next to PostgreSQL (`binwiederhier/ntfy`, port 8091), with access control on: only the API and the watchdog can publish (a token), only your phone can subscribe (a user and password you create once).
- **Config:** `Alerts:Ntfy:Url` (e.g. `http://localhost:8091`), `Alerts:Ntfy:Topic`, and the token `Alerts__Ntfy__Token` from an environment variable only. `Alerts:Provider` is `Ntfy` or `Fake` (tests and anyone without ntfy: alerts show on the page only).
- **On the phone:** install the ntfy app, add the server (the laptop's address on your Wi-Fi, e.g. `http://192.168.1.20:8091`) and subscribe to the topic. Allow it to override Do Not Disturb for urgent messages.
- **Away from home Wi-Fi** the phone can't reach the laptop. The option: point `Alerts:Ntfy:Url` at the public `https://ntfy.sh` with a long random topic name and an access token; alert text (no personal data) then passes through their server (assumed, Q3).

### The watchdog (decided)

- A second small program, **`Ops.Watchdog`** (in the API solution; `dotnet run --project Ops.Watchdog`, or a service in `docker-compose.yml`). It doesn't use the database, so it keeps working when the API or database is down.
- Every **30 seconds** it calls the API's `/health` and `/health/ops` (which says when the alert checker last ran).
  - `/health` failing for **2 minutes** → Critical "API down"; back → "Resolved".
  - The alert checker not run for **3 minutes** → Critical "Alert checker stopped".
  - Repeats every 15 minutes while it lasts (it can't be acknowledged in the app, since the app may be down).
- It sends straight to ntfy, with the same config. It logs only state changes.
- **Limits:** if the laptop itself is off or asleep, nothing runs, including the watchdog. That's accepted for running on a laptop (Q4).

### Backups and recovery (decided)

- **Backups:** `scripts/backup.sh` runs `pg_dump` (custom format, compressed) of the database to `backups/` (git-ignored) with a timestamp, keeps the last 14, and records each run in `ops_backups` (when, size, duration, success). Run daily by cron or `launchd` on the laptop (instructions in `restore.md`) (assumed, Q2).
- **Targets** (assumed, Q5): lose at most **one day** of data (daily backups); back within **1 hour** on the laptop.
- **Restore rehearsal:** `scripts/restore-rehearsal.sh`:
  1. generates a realistic dataset in a scratch database (thousands of users, families, children, posts, comments, videos, sessions);
  2. backs it up;
  3. restores it into a fresh database;
  4. checks every table's row count and a checksum of key tables;
  5. **times each part** and prints a table.
  The results go in `docs/runbooks/restore.md`. Repeat before launch and every 3 months.
- **Data Protection keys** (cookies, tokens, reset links): persisted to a folder (`DataProtection:KeysPath`), included in the backup. Without them everyone is signed out (not data loss).
- **Video:** the files are in Bunny Stream. Bunny replicates them but can't restore a deleted video. The database keeps each video's Bunny id; a lost Bunny library means creators re-upload (Q6).

### Runbooks (decided)

In `docs/runbooks/`, each linked from its alerts. Each says who's in charge, the first 15 minutes, how to find the cause, how to fix or work round it, how to check it's resolved, who to tell, and what to write up afterwards.

- `outage.md`: API down, errors spiking, database unreachable.
- `data-breach.md`: suspected or confirmed personal-data breach, including the legal clock (for example 72 hours to notify the regulator under UK/EU GDPR), what to preserve, and who to tell.
- `rollback.md`: going back to the previous version (git tag, database migrations: forward-only fix vs. restoring the backup).
- `child-safety-report.md`: from the alert to resolution: acknowledging, hiding, preserving evidence, reporting to authorities (moderator console Q5), and looking after the reviewer.
- `restore.md`: restoring the database and keys, with the timing table.

## User stories

| # | Story | Acceptance criteria | Status |
|---|-------|---------------------|--------|
| 114 | **Know it's broken first:** As the person running the app, I want my phone to alert me when it's down or failing. | API down (watchdog) and error spikes send an urgent ntfy notification within 2–5 minutes, repeated until acknowledged or resolved. | Not built |
| 115 | **Jobs I can trust:** As an app owner, I want to know when a background job fails or doesn't run. | Every job's runs, failures and last success; alerts for both; the monthly group job is Critical after 50 hours. | Not built |
| 116 | **Queues on time:** As an Admin, I want to know when moderation falls behind. | Queue ages against targets on the Operations page; alerts past target; child-safety alerts unacknowledged after 60 seconds go to the phone. | Not built |
| 117 | **No surprise bills:** As an app owner, I want to see what video and AI cost each day. | Daily cost by part; alerts over budget. | Not built |
| 118 | **Know what to do:** As the person on call, I want written steps for the worst days. | Runbooks for outage, breach, rollback, child-safety report and restore, linked from alerts. | Not built |
| 119 | **Backups that work:** As an app owner, I want proof we can restore. | Daily backups; a timed restore rehearsal, written down, repeated every 3 months. | Not built |
| 120 | **One place to look:** As an Admin, I want the app's health on one page. | Alerts, Health, Jobs, Moderation and Costs tabs; Acknowledge; no outside scripts. | Not built |

## API endpoints (all under `/api/v1`, Admin only, not built)

| Method | Path | Description |
|--------|------|-------------|
| GET | `/admin/ops/alerts` | Firing, then resolved in the last 7 days |
| POST | `/admin/ops/alerts/{id}/acknowledge` | Stop the repeats |
| GET | `/admin/ops/health?range=1h\|1d\|7d` | Requests, error rate, response times, slowest routes, outside services |
| GET | `/admin/ops/jobs` | Per job: last success, runs, failures, duration, missed |
| GET | `/admin/ops/moderation` | Queue ages against targets |
| GET | `/admin/ops/costs?days=30` | Video and AI cost per day, month against budget |
| GET | `/health/ops` (not under `/api/v1`; no auth, no details) | `{ checkerLastRun }` for the watchdog |

## Database (migration `Operations`)

- `ops_metrics`: minute (or hour, when rolled up), name, dimensions (route template, status class, job, service…: never personal data), count, sum, and the response-time buckets; unique per (period, name, dimensions).
- `ops_job_status`: job (key), last_run_at, last_success_at, last_outcome, last_duration_ms, consecutive_failures.
- `ops_alerts`: id, rule, subject (e.g. a job name), severity, status (Firing / Resolved), started_at, last_notified_at, notify_count, acknowledged_at, acknowledged_by, resolved_at; one firing row per (rule, subject).
- `ops_backups`: id, started_at, finished_at, size_bytes, succeeded, kind (Backup / RestoreRehearsal), timings (JSON, for rehearsals).
- Audit: `ops.alert.acknowledged`.

## Questions for you

1. **Keeping metrics:** 30 days, minute detail for 2 days then hourly?
2. **Backups:** daily on the laptop, keep the last 14, and alert if none in 26 hours?
3. **Away from home:** keep ntfy on the laptop only (alerts reach the phone only on the same Wi-Fi), or use the public ntfy.sh with a secret topic?
4. **Laptop asleep:** accepted that nothing alerts while the laptop is off or asleep?
5. **Recovery targets:** lose at most a day of data, back within an hour?
6. **Lost video:** is "creators re-upload" acceptable if Bunny loses a library, or should originals also be kept?

# SPEC: Sprint 12: Launch checks (load test and accessibility; being specified)

Scope (from `mvp.md`): Production Launch.

**This pass:**
- a **k6 load test** for login, the community posts feed and joining a community, run against a **staging-like setup on the laptop**, with the results below;
- an **accessibility check** (keyboard, colour contrast, labels, screen readers) of registration, the dashboard and the feed screens, with the problems fixed;
- **accessibility requirements** for Kids Zone and the assistant, whose screens aren't built yet.

**Not in this pass:** a real staging server (laptop results are a baseline, not a capacity promise); the video feed (`GET /feed/videos`, not built; added to the script when it is); building the Kids Zone and assistant screens.

Answers given in review are marked **(decided)**; guesses waiting for an answer are **(assumed, Qn)**.

## Load test (decided)

### Staging on the laptop

- **`ASPNETCORE_ENVIRONMENT=Staging`**, the API built in **Release**, its own database **`village_staging`** in the local PostgreSQL. `scripts/staging.sh` creates and migrates the database, seeds it, builds and starts the API on `http://localhost:5290` (the dev API stays on 5190).
- **Production-like settings** (`appsettings.Staging.json`): email verification as in production, the Fake video and call providers (no outside calls), background jobs on, logging at Warning.
- **One difference: the login limit.** Login allows 10 tries a minute per IP, and every simulated user comes from the laptop's one IP. Staging raises `RateLimits:LoginPerMinute` so the load can be measured. The real limit is proven by the existing automated tests (`RateLimitTests`); the membership limit (30 changes a minute per user) stays as in production, since it's per user.
- **Seeded data** (`dotnet run --project Api -- seed-load-data`, Staging or Development only, refuses to run anywhere else, Production above all; running it again adds nothing): about **5,000 accounts** (4,000 Parents with families and 1–3 children, plus Mentors and Specialists), all verified with a known test password, the Topic and Monthly communities, memberships, **20,000 posts** and **60,000 comments** spread unevenly (a few busy communities, many quiet ones), likes. Test logins are `load-NNNN@village.test`.

### Scenarios

| Scenario | What each simulated parent does | Think time |
|---|---|---|
| **Login** | `POST /auth/login?useCookies=true` with a seeded account, then `GET /users/me` | 1–3 s |
| **Posts feed** | Signed in: `GET /communities/{id}/posts` (first page), then 1–2 more pages with the cursor, in a community they've joined (busy and quiet) | 2–5 s |
| **Join community** | Signed in: `POST /communities/{id}/join` on a Topic community, then `GET /communities/{id}`, then `POST /communities/{id}/leave` | 3–6 s |

Mix while running together: 20% login, 60% feed, 20% join.

### Load

- **Expected size:** about 1,000 daily active parents at launch; a busy evening peak of about **50 at once** (assumed, Q1).
- **Baseline run:** ramp to **50** simulated parents over 2 minutes, hold **5 minutes**, ramp down over 1 minute.
- **Stress run:** ramp to **200** over 5 minutes, to find where it breaks (it's allowed to fail thresholds; the point is where).

### Pass thresholds (baseline run)

| Request | p95 | p99 |
|---|---|---|
| Login | under 800 ms (password hashing is deliberately slow) | under 1,500 ms |
| `GET /users/me` | under 200 ms | under 500 ms |
| Posts feed, any page | under 300 ms | under 800 ms |
| Join or leave | under 400 ms | under 1,000 ms |

- **Errors:** under 1% of requests (anything other than the expected status).
- k6 fails the run when a threshold is missed.

### Results

Filled in by the run (laptop model, CPU, memory, .NET and PostgreSQL versions recorded with them).

| Run | Date | Requests | Error rate | Login p95 / p99 | Feed p95 / p99 | Join p95 / p99 | Passed |
|---|---|---|---|---|---|---|---|
| Baseline (50) | — | — | — | — | — | — | — |
| Stress (200) | — | — | — | — | — | — | — |

## Accessibility (decided)

### Standard and screens

- **WCAG 2.2, level AA.**
- **Checked and fixed now:** registration (`/register`, and `/login`, which shares the form parts), the dashboard (`/dashboard`), the feed screens (the `/home` shell, and the community posts feed on `/communities/:id`), plus the shared header and navigation they use.
- **Requirements only** (screens not built): Kids Zone and the assistant (below).

### What's checked

- **Keyboard:** every action works with the keyboard alone; focus order follows the page; focus is always visible (at least 3:1 against its background); no keyboard traps; dialogs move focus in and return it; a "Skip to content" link.
- **Colour contrast:** text at least **4.5:1** (3:1 for large text); icons, borders of inputs and focus rings at least **3:1**; nothing relies on colour alone.
- **Labels:** every input has a visible label tied to it; required fields marked; errors tied to their field (`aria-describedby`) and announced; buttons and links have names that make sense on their own.
- **Screen readers:** landmarks (`header`, `nav`, `main`), one `h1` per page and headings in order, live regions for status and errors (polite for status, assertive only for errors that stop the person), images with text alternatives (or hidden when decorative), the page title changes with the route.
- **Also:** tap targets at least 24×24 px (ours are 44, `--touch-target`); motion respects `prefers-reduced-motion`; text still works at 200% zoom and 320 px wide.

### Method

- **axe-core** runs inside the page tests (Vitest) on each screen and state (empty, filled, errors). The test setup has no real browser layout, so axe's contrast rule can't run there; instead:
- **a contrast test** checks every text/background and UI/background colour pair defined in `theme.css` against the ratios above;
- **keyboard tests** (Testing Library `user-event`) tab through each screen and check order, focus and that each action works;
- **code review** for what tools can't judge (sensible names, announcements);
- **a manual screen reader check** with VoiceOver (macOS and iOS) and NVDA, from a short checklist in `docs/accessibility.md`, by a person (Q2).

### Kids Zone requirements (for its web step)

- **PIN pad:** digit buttons named by their digit, plus "Delete" and "Enter"; the dots say "2 of 4 digits entered", never the digits; focus starts on the pad; a wrong PIN is announced (`role="alert"`) with the tries left; the lock says until when.
- **Kids Home:** thumbnails' text alternative is the video title; targets at least **64 px** (small hands, assumed Q3); the whole page works with the keyboard and a switch device.
- **Player:** play/pause, captions and "Back to videos" are labelled buttons, keyboard-operable (Space/Enter); captions on by default if the video has them (assumed Q3).
- **"Play the next video" countdown:** announced once, with **Stop** focused; with reduced motion, a number, no animation.
- **"That's today's watching time":** announced (`role="alert"`), focus moves to it.
- The axe and keyboard tests above run on every Kids Zone screen.

### Assistant requirements (for its web step)

- **Conversation:** a `role="log"` region (polite); a new answer is announced **once, when complete** (never word by word while it streams).
- **Safe guidance** (danger topics) is announced assertively, with the contacts as a list of links (`tel:`).
- **Each answer:** its sources as a list of links named by title; the "isn't medical advice" notice tied to the answer; **"Report this answer"** and Helpful / Not helpful as labelled buttons.
- **Report dialog:** focus moves in, stays in, returns to the Report button.
- **Question box:** a visible label; Enter sends, Shift+Enter adds a line; the limit message ("You can ask again at…") tied to the box and announced.
- **"Get help now"** reachable in one Tab from the top of the page.
- The axe and keyboard tests above run on every assistant screen.

### Results

Filled in by the checks: each problem found, its WCAG criterion, the screen, and the fix.

| # | Screen | Problem | WCAG | Fix |
|---|---|---|---|---|
| — | — | — | — | — |

## Questions for you

1. **Expected load:** about 50 parents at once at peak (1,000 a day) at launch, or should the baseline aim higher?
2. **Screen reader check:** can you (or someone) run the 15-minute VoiceOver/NVDA checklist once the fixes are in? It's the one check that can't be automated.
3. **Kids Zone:** 64 px targets for children, and captions on by default?

# SPEC: Mobile app (Expo; being specified)

**Goal:** a phone app for parents, mentors and specialists with the web app's features and safety rules, built on one shared API client so web and mobile can't drift apart (decided December 2026, DECISIONS.md 9).

**This pass covers:**
- a **shared client package** `packages/client` (`@village/client`): the API types, the one HTTP client, every `*Api` interface and the in-memory stubs, used by both `web/` and `mobile/`;
- an **Expo (React Native) app** in `mobile/` with sign-in, the Family Dashboard, communities, the posts feed, video, Kids Zone with its PIN gate, and the account screens, including **report**, **block** and **account deletion** inside the app;
- the API pieces these screens need that weren't built yet: reporting posts, comments and people, blocking (Sprint 4 and Sprint 12 moderator console), account deletion and export (Sprint 5 "Account deletion and data export", Sprint 11), Kids Zone mode and content (Sprint 10).

**Not in this pass:** the staff tools (Admin, Moderator console, review queue, Creator Studio), which stay on the web (push notifications are in, see "Push notifications"); the AI assistant (not built); live video calls in sessions; App Store and Play Store builds (EAS); offline use; a tablet layout.

### Shared client package (decided)

- **npm workspaces** at the repo root: `packages/client`, `web`, `mobile`. `npm install` at the root installs all three.
- `@village/client` is plain TypeScript with no browser or React Native imports: `createApiClient(baseUrl, auth)`, the `AuthApi`, `FamilyApi`, `CommunityApi`, `PostApi`, `VideoApi`, `VideoFeedApi`, `SettingsApi`, `ModerationApi`, `KidsZoneApi` and `AccountApi` interfaces, `ApiError`, the shared rules (`childRules`, `videoRules`, validators) and the stubs.
- **Sign-in is pluggable** (`auth`):
  - **web:** the session cookie (`credentials: 'include'`, login with `?useCookies=true`), as now;
  - **mobile:** bearer tokens. The client sends `Authorization: Bearer`, refreshes once on a `401` (`POST /auth/refresh`) and retries the call; a failed refresh signs out. It never refreshes twice at once.
- The web app keeps its behaviour and its tests. `stubAuthApi`'s localStorage is replaced by a small storage interface, so the same stub runs in Jest.
- `uploadFile` (XMLHttpRequest with progress, straight to the video service) works in both, since React Native has XMLHttpRequest.

### The app (decided)

- **Expo** with **Expo Router**, TypeScript, run in **Expo Go** during development. Push notifications need a **development build** instead (`npx expo run:ios` / `run:android`), since Expo Go can't give the app its own device token. Tests: Jest (`jest-expo`) and React Native Testing Library, against the stubs.
- **Where it finds the API:** `EXPO_PUBLIC_API_BASE_URL` in the root `.env` (for example `http://192.168.1.20:5190`, the laptop's address on the Wi-Fi). The API runs with `--urls http://0.0.0.0:5190` so the phone can reach it. The app shows a clear "Can't reach The Village" screen with Try again, as the web app does. No CORS is needed: CORS is a browser rule.
- **Tokens** are kept only in **SecureStore** (iOS Keychain, Android Keystore), never in AsyncStorage or logs. Signing out calls `POST /auth/logout` and deletes them.
- **Look:** the same tokens as `web/src/theme.css` (colours, fonts, spacing, radii) in `mobile/src/theme.ts`, kept in step by a test that compares the two.
- **Tabs:** Home (Family Dashboard), Feed, Communities, Videos, Account. Kids Zone is a separate screen stack with no tabs.

### Screens (decided)

| Area | Screens |
|---|---|
| **Sign-in** | Log in, Register (date of birth, role), Forgot password, Profile setup; reset and verify links open in the browser (the web pages) |
| **Home** | Family Dashboard (stage, milestones, groups), Add / edit child, Enter Kids Zone |
| **Communities** | Discover (search, kind, age), My communities, Community detail with its posts, Join / Leave (shown at once, undone with a message if the call fails) |
| **Feed** | Community posts feed, Post detail with comments, Write a post, Edit / delete own post or comment, Like |
| **Videos** | Swipe feed and player (`expo-video`, HLS), Upload (creators: pick a file, title, description, progress, Cancel, then "processing" until ready), Report a video |
| **Report and block** | Report a post, comment, video or person (reason, optional note); Block the author of a post, comment or video (with the confirmation "You won't see each other's posts or comments anywhere"); Blocked people with Unblock |
| **Kids Zone** | Choose a child, Set PIN (with the account password), Kids Home, Kids videos and player, "Time's up" screen, PIN pad (leave, settings, links, continue) |
| **Account** | Profile, Notifications (permission and per-type switches, SPEC "Push notifications"), Kids Zone settings per child (play next, daily minutes), Kids Zone PIN, Blocked people, Download my data, **Delete my account** (password, then a final confirm), Sign out |

### Reports and blocks (decided)

- **Reporting** uses the endpoints from the moderator console section: `POST /posts/{id}/report`, `/comments/{id}/report`, `/users/{id}/report` and the existing `/videos/{id}/report`, each `{ reason, note? }` → `204`. Reasons are a fixed list; the note is at most 500 characters and is never logged. Reporting the same thing twice is `204` and counted once. After reporting, the app says "Thanks, a moderator will look at this" and hides the item for the reporter.
- **Blocking** follows Sprint 4's rules ("Blocking (decided)"): `POST /posts/{id}/block-author` and `/comments/{id}/block-author` → `204` block the author without revealing their user id; `GET /users/me/blocks` lists `{ blockId, displayName, blockedAt }`, and `DELETE /users/me/blocks/{blockId}` undoes one. Blocking hides each person's posts, comments and videos from the other, both ways, and the blocked person isn't told. Blocking yourself is `403 CannotBlockSelf`. A video's uploader is blocked through the same rule (`POST /videos/{id}/block-author`).

### Account deletion and export (decided)

- As in Sprint 5, "Account deletion and data export": `GET /users/me/export` (once an hour, `no-store`) and `DELETE /users/me { password }` (a wrong password is `400 PasswordIncorrect`, audited `user.deleted`).
- **In the app:** Download my data saves the JSON file and opens the share sheet. Delete my account explains what's removed, asks for the password, then a last "Delete" button; afterwards the tokens are deleted and the app shows the sign-in screen. Deleting is refused inside Kids Zone, as everything else is.

### Kids Zone on the phone (decided; answers Kids Zone question 4)

The web cookie's rule, "the server only answers Kids Zone calls until the PIN is entered", holds on the phone through **Kids Zone tokens**:
- On the phone, `POST /kids-zone/enter { childId }` (sent with the parent's bearer token) returns **a new access and refresh token pair** marked with the child's id and when Kids Zone started, alongside `{ childId, nickname, ageRange }`. No cookie is set.
- **The app throws away the parent's tokens** and keeps only the Kids Zone tokens in SecureStore. So nothing on the phone can reach the parent's account, and closing or restarting the app lands in Kids Zone again.
- **The API gate treats a Kids Zone token like the cookie:** only the Kids Zone endpoints, `GET /users/me` and token refresh; everything else is `403 KidsZoneActive`. Refreshing a Kids Zone token gives a Kids Zone token.
- `POST /kids-zone/exit { pin }` with the right PIN returns **a normal token pair** for the parent (`204` with the cookie on the web, `200` with tokens on the phone). Wrong PINs and the lockout are as on the web.
- **Signing out** isn't possible inside Kids Zone; a password reset elsewhere ends it (the tokens stop working at the next refresh) and the app shows sign-in.
- The app hides the tab bar, and Android's back button doesn't leave Kids Home. iOS Guided Access and Android screen pinning are suggested in the app's Kids Zone help text; the app can't turn them on itself.

### Accessibility (decided)

The rules from "Launch checks" apply: every control has an `accessibilityLabel` and role, tap targets are at least 44 points, text follows the phone's text size, nothing depends on colour alone, the swipe feed and the Kids Zone countdown respect Reduce Motion, and VoiceOver and TalkBack read each screen in order.

### User stories

| # | Story | Acceptance criteria | Status |
|---|---|---|---|
| 106 | **Phone sign-in:** As a user, I want to sign in on my phone and stay signed in. | Tokens in SecureStore; refresh on `401`; failed refresh shows sign-in. | Not built |
| 107 | **Same features:** As a parent, I want the dashboard, communities, feed and videos on my phone. | The screens above, with the same rules and messages as the web. | Not built |
| 108 | **Report on the phone:** As a user, I want to report a post, comment, video or person. | Reason and optional note; `204`; item hidden for me. | Not built |
| 109 | **Block on the phone:** As a user, I want to block someone and undo it later. | Block the author of a post, comment or video; Blocked people with Unblock. | Not built |
| 110 | **Delete my account on the phone:** As a user, I want to delete my account without a computer. | Password, final confirm, `DELETE /users/me`; signed out afterwards. | Not built |
| 111 | **Kids Zone on the phone:** As a parent, I want to hand my phone to my child safely. | Kids Zone tokens replace mine; every other call `403`; restart stays in Kids Zone; only the PIN gets out. | Not built |

## Questions for you

1. **Download my data:** the share sheet (save to Files, email, and so on) is the plan. Fine?
2. **Biometrics:** let the parent leave Kids Zone with Face ID or a fingerprint as well as the PIN? Not planned: a child can sometimes pass a parent's face unlock while they sleep.
3. **Minimum versions:** whatever Expo's current SDK supports (iOS 15.1+, Android 7+)?

# SPEC: Push notifications (phone and web; being specified)

**Goal:** the notifications the app already writes (the in-app bell, `Notifications/NotificationService`) also reach people as push notifications on their phone (iOS, Android) and in their web browser, with a clear permission request, an on/off switch per type, and text that can never carry a child's name, anyone's name, or anything a person wrote (decided December 2026, DECISIONS.md 10).

**This pass covers:** push devices and preferences, a dispatcher that sends every saved notification, direct senders for Apple (APNs), Google (Firebase Cloud Messaging) and browsers (Web Push), the web app's service worker and settings page, and the phone app's permission screen, settings and taps (built with the Mobile app, SPEC "Mobile app").

**Not in this pass:** new kinds of notification (for example "someone commented on your post", Sprint 4); sending the email copies (`notifications.email`); SMS; quiet hours; a badge count on the app icon; notifications about staff tools beyond the existing review-queue alert.

### What a notification says (decided)

- **One fixed sentence per kind**, written in the code (`Notifications/PushText.cs`). `PushText.For(kind)` takes only the kind: there is no way to pass a name, title, nickname, note or post text into it. The title is always **"The Village"**.
- **Discreet on the lock screen:** bad news says only that there's an update; the details are in the app, after sign-in.
- **The data sent with it** is the notification id, the kind and the in-app link (`/videos/{id}`, `/sessions/{id}`, `/mentor/application`), ids only.
- **Tests:** every kind has a sentence; no sentence has a placeholder; a run that creates a child, a titled video and a session, then sends every kind, finds none of their names or titles in anything handed to a sender.

| Kind | Who gets it | Sentence |
|---|---|---|
| `VideoApproved` | Uploader | Your video is now published. |
| `VideoRejected` | Uploader | There's an update on a video you uploaded. |
| `VideoRemoved` | Uploader | There's an update on one of your videos. |
| `VideoRestored` | Uploader | One of your videos is back up. |
| `VideoFailed` | Uploader | A video you uploaded couldn't be processed. |
| `VideoCommented` | Uploader | Someone commented on your video. |
| `ReviewQueueStale` | Admins | Videos have been waiting a while for review. |
| `SessionReminder24h` | Registered | A session you signed up for starts tomorrow. |
| `SessionReminder15m` | Registered | A session you signed up for starts in 15 minutes. |
| `SessionPlaceOpened` | Waitlisted | A place opened up in a session you're waiting for. |
| `SessionChanged` | Registered | A session you signed up for has changed. |
| `SessionCancelled` | Registered | A session you signed up for was cancelled. |
| `MentorApplicationReceived` | Applicant | We've received your Mentor application. |
| `MentorApplicationInReview` | Applicant | Your Mentor application is being reviewed. |
| `MentorApplicationApproved` | Applicant | Your Mentor application was approved. |
| `MentorApplicationRejected` | Applicant | There's an update on your Mentor application. |
| `MentorApplicationSuspended` | Mentor | There's an update on your Mentor role. |
| `MentorApplicationReinstated` | Mentor | Your Mentor role is active again. |

A new kind can't be added without a sentence: the "every kind" test fails.

### Types and preferences (decided)

- Kinds are grouped into **types**, which are the switches people see: **Videos** (the six video kinds), **Sessions** (the five session kinds), **Mentor program** (the six Mentor kinds) and **Reviewing** (`ReviewQueueStale`, shown only to Admins).
- **Every type is on** once push is turned on. Turning a type off stops its push notifications on all of the person's devices; the in-app bell is unchanged.
- On Android each type is also a **notification channel**, so the phone's own settings show the same names.
- `notification_preferences` keeps only the switches someone turned off.

### Asking permission (decided)

- **Never at first launch, and never without a reason on screen.**
- **Phone:** the app shows its own explanation screen first:
  - when: after the first session sign-up, after the first video upload, or from Account → Notifications;
  - what it says: what you'll be told about, that notifications never include names or what anyone wrote, and that each type can be turned off;
  - buttons: **Turn on** (then the system prompt: iOS alert, sound and badge; Android 13+ `POST_NOTIFICATIONS`) and **Not now** (the app doesn't ask again for 30 days, except from Account → Notifications).
  - If the system permission is off, Account → Notifications says so and offers **Open settings**.
- **Web:** only from **Settings → Notifications → Turn on notifications** (browsers require a click). If the browser has blocked the site, the page says how to unblock it. The browser's prompt is never shown on its own.

### Devices (decided)

- **`push_devices`:** id, user id, platform (`Ios`, `Android`, `Web`), the APNs device token or FCM registration token, or for Web Push the endpoint plus the `p256dh` and `auth` keys, created at, last seen at, failure count.
- `PUT /push/devices` registers or refreshes the current device and returns `{ deviceId }`. A token or endpoint is unique: registering one that belongs to another account moves it (a shared phone or browser after a new sign-in). At most **10 devices** per person; the oldest is dropped.
- `DELETE /push/devices/{deviceId}` removes one of your own (`404` otherwise). **Signing out** removes the device first. A password reset or account deletion removes every device.
- Tokens and endpoints are **never logged** and never returned by the API.
- **Inside Kids Zone** a device can't be registered or removed (the gate's `403 KidsZoneActive`).

### Sending (decided)

- **Outbox:** a notification row is saved with everything else in its transaction, as now. **`PushDispatcher`** (a background service, every 10 seconds, `Push:DispatchEnabled=false` in tests) picks up unsent rows, checks the person's preferences, and sends to each of their devices.
- Each row records `pushed_at` and `push_attempts`. A failed send is retried after 1, 5 and 30 minutes, then dropped.
- **Expiry:** a notification that's too old is dropped, not sent: `SessionReminder15m` after 15 minutes, `SessionReminder24h` after 12 hours, everything else after 24 hours. The same limit is passed to Apple (`apns-expiration`), Google (`ttl`) and browsers (`TTL`).
- **Dead devices are removed:** APNs `410` or `BadDeviceToken`; FCM `UNREGISTERED` or an invalid token; Web Push `404` or `410`.
- **Senders** (`IPushSender`, one per platform; `Push:Provider` `Fake` or `Live`):
  - **APNs:** HTTP/2 to `api.push.apple.com` (`api.sandbox.push.apple.com` for development builds), token auth with an ES256 JWT from the `.p8` key, renewed every 50 minutes. `Push__Apns__KeyId`, `Push__Apns__TeamId`, `Push__Apns__BundleId`, `Push__Apns__PrivateKey`, `Push__Apns__Sandbox`.
  - **FCM:** the HTTP v1 API (`fcm.googleapis.com/v1/projects/{id}/messages:send`), an OAuth token from the service account, renewed before it expires. `Push__Fcm__ProjectId`, `Push__Fcm__ServiceAccountJson`.
  - **Web Push:** VAPID (ES256) and `aes128gcm` payload encryption (RFC 8291). `Push__WebPush__PublicKey` (also served by `GET /push/web-key`), `Push__WebPush__PrivateKey`, `Push__WebPush__Subject` (a `mailto:` or https address).
  - The keys come **only from environment variables**. With `Live` and a key missing, the API refuses to start and names the missing variable. Provider tests use a fake `HttpMessageHandler`; no test calls Apple, Google or a browser vendor.
- **Logs** hold only the kind, the platform and the result. Never tokens, endpoints or the text.

### Tapping a notification (decided)

- **Phone:** opens the app at the link. If the app is signed out, sign-in first, then the link. **In Kids Zone** the app shows the PIN pad; with the right PIN it leaves Kids Zone and opens the link, otherwise it stays in Kids Home.
- **Web:** the service worker (`/sw.js`, served from the site's root) shows the notification and opens or focuses the app at the link. In Kids Zone the app's gate sends it to `/kids`. The Content Security Policy allows `worker-src 'self'`.

### Personal data (decided)

The data export includes each device's platform, created and last-seen dates (never the token) and the switched-off types. Account deletion removes them.

### API

| Method | Path | Notes |
|---|---|---|
| PUT | `/push/devices` | `{ platform, token }` or `{ platform: "Web", endpoint, keys: { p256dh, auth } }` → `{ deviceId }` |
| DELETE | `/push/devices/{deviceId}` | Remove one of your devices → `204` |
| GET | `/push/web-key` | `{ publicKey }` for the browser's subscription |
| GET | `/users/me/notification-preferences` | `{ types: [{ type, push }] }`; Reviewing only for Admins |
| PUT | `/users/me/notification-preferences` | `{ type, push }` → `204` |

### Database

Migration `Push`: `push_devices` (unique token, unique endpoint, check: a token for iOS and Android, an endpoint and both keys for Web), `notification_preferences` (user id, type; primary key both), and `notifications.pushed_at`, `notifications.push_attempts`.

### User stories

| # | Story | Acceptance criteria | Status |
|---|---|---|---|
| 112 | **Asked politely:** As a user, I want to know why before I'm asked to allow notifications. | Explanation screen first; never at launch; Not now waits 30 days. | Not built |
| 113 | **Choose what I get:** As a user, I want to turn off one type of notification. | Per-type switches; the bell is unchanged. | Not built |
| 114 | **Nothing private on the lock screen:** As a parent, I want notifications that never show my child's name. | Fixed sentences; the no-names test passes. | Not built |
| 115 | **Phone push:** As a user, I want notifications on my iPhone or Android phone. | APNs and FCM; tapping opens the right screen. | Not built |
| 116 | **Browser push:** As a user, I want notifications in my browser. | Web Push from Settings; tapping opens the app. | Not built |
| 117 | **Signed out means quiet:** As a user, I want no notifications on a device I signed out of. | Sign-out removes the device; password reset removes all. | Not built |

## Questions for you

1. **Not now:** wait 30 days before asking again?
2. **Admins' review alert:** push it too, as planned, or keep it in-app?
3. **Development builds:** an Apple Developer account and a Firebase project are needed to try push on real phones. Will you set those up, or test with the Fake sender until launch?
