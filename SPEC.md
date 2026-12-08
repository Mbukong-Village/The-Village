# SPEC — Sprint 1: Authentication & User Management

Scope: Sprint 1 of `mvp.md`. Sprint 0 constraints: Azure hosting, Terraform-managed infra, all calls routed through the API Gateway.
**Exit criteria:** a user can create an account, log in, and log out.

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 1 | **Register:** As a visitor, I want to create an account with email, password, date of birth and my role (Parent, Mentor or Specialist) so I can use the app. | Email is unique; password ≥ 8 chars with upper, lower, digit and symbol; date of birth required; anyone under 10 is refused and told a parent must add them; Parent is granted at once, Mentor or Specialist creates a pending role request; a verification email is sent; the account stays `pending` until verified. |
| 2 | **Login:** As a user, I want to log in so I can reach my account. | Only verified accounts can log in; web gets an HttpOnly session cookie, mobile gets an access token and a refresh token; a wrong password gives a generic error; 5 failures lock the account for 15 min; more than 10 attempts a minute from one IP get `429`. |
| 3 | **Logout:** As a user, I want to log out so no one else can use my session. | Web: the cookie is cleared. Mobile: refresh tokens on all the user's devices stop working (access tokens expire within 15 min). Protected calls then return 401. |
| 4 | **Forgot password:** As a user, I want to reset a forgotten password by email. | The response is the same whether or not the email exists; the link is single-use and expires in 30 min; a reset revokes all sessions. |
| 5 | **Profile setup:** As a new user, I want to complete my profile after first login so others know who I am. | First name, last name and display name required; phone and photo optional; `profile_completed_at` is set; the user is sent to setup until it's done; the profile can be edited later. |
| 6 | **Child profiles:** As a parent, I want to add and manage my children's profiles so they are part of the community. | *Built in Sprint 2 (stories 10–14), with a nickname and birth month and year instead of names and a full date of birth.* Only Parents can add them; children have no email or login; only the parent can view, edit or delete them; deleting the parent's account deletes them. |
| 7 | **Child turns 10:** As a parent, I want to decide what happens to my child's profile when they turn 10. | On or after the 10th birthday the parent is asked to **keep** it (no further prompts), **upgrade** it (parent enters the child's email; a new account is created with the profile data, the child gets a set-password link, and the child profile is removed), or **delete** it. |
| 8 | **Approve roles:** As an Admin, I want to approve or reject Mentor and Specialist requests so only trusted people get those roles. | Admins see pending requests; approving grants the role (recording who and when); rejecting records who and when; Specialist credentials are checked outside the app. |
| 9 | **Manage roles:** As an Admin, I want to see all users and change their roles. | Only Admins can list users or change roles (Parents and others get `403`); the new list replaces the old one; Admin can't be added or removed this way; granting a requested role approves the request. |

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
| POST | `/auth/register` | — | Create account, send verification email |
| POST | `/auth/verify-email` | — | Confirm email with a token |
| POST | `/auth/login` | — | `?useCookies=true`: set session cookie (web). Otherwise return access token (15 min) and refresh token (14 days) |
| POST | `/auth/refresh` | refresh | Rotate tokens |
| POST | `/auth/logout` | cookie / bearer | Clear cookie; invalidate refresh tokens |
| POST | `/auth/forgot-password` | — | Email a reset link |
| POST | `/auth/reset-password` | — | Set a new password with a token |
| GET / PUT | `/users/me` | cookie / bearer | Read / update own account and profile |
| | `/family/children…` | cookie / bearer | Child profiles: built in Sprint 2 (see below) |
| POST | `/family/children/{id}/keep` | cookie / bearer | Keep as child profile after age 10 (not built yet) |
| POST | `/family/children/{id}/upgrade` | cookie / bearer | Turn into the child's own account (age 10+, not built yet) |
| GET | `/users?page=&pageSize=` · `/users/{id}` | Admin | List / view users |
| PATCH | `/users/{id}/status` | Mod, Admin | Suspend or activate |
| GET | `/roles` | Admin | List roles |
| PUT | `/users/{id}/roles` | Admin | Replace a user's roles, e.g. `["Parent","Specialist"]` (not Admin) |
| GET | `/role-requests` | Admin | List role requests (filter by status) |
| POST | `/role-requests/{id}/approve` · `/reject` | Admin | Approve or reject a request |

Web clients use Identity's session cookie (HttpOnly, Secure, SameSite=Lax, 14 days sliding). Mobile clients send `Authorization: Bearer`. Every endpoint accepts either. Rate limits per IP: login 10/min, register 5/hour, forgot-password 5/hour. CORS allows only origins in `Cors:AllowedOrigins`, with credentials. Until email is wired up, verification and reset links are written to the API log.

## Database tables (PostgreSQL)

- **users:** `id` (uuid PK), `email` (unique), `password_hash`, `status` (pending / active / suspended), `email_verified_at`, `failed_logins`, `locked_until`, `last_login_at`, `created_at`, `updated_at`
- **profiles:** `user_id` (PK, FK users), `first_name`, `last_name`, `display_name`, `date_of_birth`, `phone` (null), `avatar_url` (null), `bio` (null), `profile_completed_at`, `created_at`, `updated_at`
- **child_profiles:** replaced in Sprint 2 by `families` and `children` (see below).
- **roles:** `id`, `name` (unique), `description`. Seeded: Parent, Mentor, Specialist, Moderator, Admin
- **role_requests:** `id`, `user_id`, `role_id`, `status` (pending / approved / rejected), `reviewed_by` (null), `reviewed_at` (null), `created_at`
- **user_roles:** `user_id`, `role_id` (composite PK), `granted_by`, `granted_at`
- **refresh_tokens:** `id`, `user_id`, `token_hash`, `expires_at`, `revoked_at`, `created_at` (unused while Identity's built-in tokens are used; kept for per-device logout later)

## Decisions

1. One community: the app is the village. There is no village entity, and roles are app-wide.
2. Roles are Parent, Mentor, Specialist, Moderator and Admin. Users pick Parent, Mentor or Specialist at sign-up; Mentor and Specialist need Admin approval. Only Parents manage child profiles; children have no login.
3. Anyone under 10 (by date of birth) must be a child profile under a parent.
4. Sign-in is email and password only, and email must be verified before login.
5. Identity is our own: ASP.NET Core Identity (no Entra External ID), using its built-in cookie for web and its bearer/refresh tokens for mobile. Tokens are opaque (Data Protection), not JWTs, so production needs a shared, persisted Data Protection key ring. Verification, reset and set-password links use Identity's token providers, so no token table is needed for them.
6. Tokens: access 15 min, refresh 14 days. Lockout: 15 min after 5 failed logins. Password: 8+ characters with an uppercase letter, a lowercase letter, a digit and a symbol.
7. Stack: Azure Database for PostgreSQL (EF Core + Npgsql); Azure Communication Services for email.
8. Clients: web now, mobile later.
9. At 10, the parent chooses to keep, upgrade or delete the child profile.
10. One managing parent per family: each child profile has exactly one parent account. Other adults can have their own accounts but no access to the children.
11. Admins are chosen by the app owners and team only: the `Admin:Emails` config list (Azure app settings in production). On startup the API gives Admin to verified users on the list and removes it from everyone else. Role changes reach web sessions within about a minute and mobile access tokens within 15 minutes.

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

Labels read "0 months", "1 month", "1 year", "2 years 3 months" or "Expecting". Stage names, summaries and milestones live in the database (`journey_stages`, `journey_milestones`), so the content team can change them without a code change. The seed text starts with `[PLACEHOLDER]` (`api/Api/Data/JourneySeed.cs`).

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
| 15 | **Family dashboard:** As a Parent, I want to see my family at a glance after logging in. | Greeting, profile summary, one card per child (nickname, age label, age range, stage name and summary, first 3 milestones), Add child; a friendly empty state with "Add your first child"; skeletons while loading and Try again on errors; one column on phones. |
| 16 | **Your groups:** As a Parent, I want to see my groups and recent moves. | Lists current groups and a note for each change in the last 30 days, e.g. "You moved to Month 7 this month". No members, no child details. |
| 17 | **Move automatically:** As a Parent, I want to move groups as my child grows, without doing anything. | Done by the daily job and on every change, as above. An Admin can run the job by hand. |

## API endpoints (all under `/api/v1`)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| GET / POST | `/family/children` | Parent | List (oldest first, expected babies last) / add a child |
| GET / PUT / DELETE | `/family/children/{id}` | Parent | View / edit / remove one of your children (`404` otherwise) |
| GET | `/family/dashboard` | Parent | Display name and, per child: nickname, age label, age range, stage name and summary, first 3 milestones. Creates the family on first call. |
| GET | `/family/groups` | Parent | Current groups (`id`, `name`, `kind`, `joinedAt`) and moves in the last 30 days (`from`, `to`, `movedOn`) |
| POST | `/admin/cohorts/reconcile` | Admin | Run the daily job now; returns `{ families, moves, failed }` only |

A child in a response: `id`, `nickname`, `birthYear`, `birthMonth`, `isExpecting`, `ageInMonths` (null while expecting), `ageLabel`, `ageRange` (`key`, `label`), `journeyStage` (`id`, `name`), `createdAt`. Errors are problem+json: `400` with field errors, `404 child_not_found`, `409 child_limit_reached`.

## Database (PostgreSQL)

- **families:** `id`, `owner_user_id` (unique, FK users, cascade), `created_at`.
- **children:** `id` (uuid), `family_id` (FK, cascade), `nickname` (≤ 50), `birth_year`, `birth_month` (check 1–12), `is_expecting`, `created_at`. No age or range is stored.
- **journey_stages:** `id`, `name`, `min_age_months`, `max_age_months` (inclusive; null for Expecting), `summary`. **journey_milestones:** `id`, `stage_id` (FK, cascade), `title`, `description`. Seeded: 7 stages, 3 placeholder milestones each, with fixed IDs.
- **communities:** `id`, `key` (unique; e.g. `month-7`, null for Topic), `name`, `description`, `kind` (`Monthly` / `Topic`), `month_number`, `sort_order`, `is_active`, `archived_at`, `created_by_user_id`, `created_at`.
- **community_memberships:** `id`, `user_id`, `community_id`, `joined_at`, `left_at` (null while current), `opted_out`, `source` (`Auto` / `Joined`); unique (`user_id`, `community_id`); `xmin` as row version.
- **cohort_move_events:** `id`, `user_id`, `from_community_id` (null for a join), `to_community_id` (null for a leave), `moved_on`, `created_at`.
- **scheduled_job_runs:** `job_name` (PK), `last_completed_at`.

## Still open from Sprint 2

1. **Turning 10:** build Sprint 1 Story 7 (keep, upgrade or delete) now that 10–17-year-olds can be added?
2. **Support access:** should Admins or Moderators ever see a family's children, for support?
3. **Non-Parents:** can a Mentor or Specialist who is also a parent add the Parent role themselves? (Today they see a short explanation on the dashboard.)
4. **Journey content:** the stage summaries and milestones are placeholders; who writes them, and is "first 3 milestones" the right number?
5. **Time zone:** ages and moves use UTC. Is that acceptable for families far from UTC (a move can show up to a day early or late)?
6. **Platform:** `mvp.md` staffs a React Native developer; Sprint 2 was built for web. When does mobile start?
7. **Opting out:** the data supports it, but there is no "leave group" button yet. It arrives with Sprint 3's Leave.

---

# SPEC: Sprint 3: Community Foundation

Scope (from `mvp.md`): **Frontend:** Community List, Group Detail, Community Discovery. **App tier:** Community Logic, Membership Workflows. **Backend:** Community Service, Group APIs. **Deliverables:** Join Community, Leave Community, Browse Communities.

Nothing in this section is built yet. Where something depends on an open question it is marked **(assumed, Qn)**.

## How Sprint 2's monthly groups become communities

They already are: Sprint 2 built the Monthly groups in the `communities` table with kind `Monthly`, so Sprint 3 needs **no rename or data migration**. Sprint 3 adds:
- **Topic communities**, created by Admins (e.g. "Sleep", "Feeding", "Single parents");
- browsing, searching, a detail page, discovery, and **Join / Leave** for both kinds;
- member counts.

The daily job keeps maintaining Monthly memberships exactly as in Sprint 2. Topic memberships are never touched by it.

## Rules

1. **Two kinds:** Monthly (age-based, maintained by the system) and Topic (subject-based, joined by choice).
2. **Admins create communities.** Admins create, edit and archive Topic communities. Monthly communities come from the `Cohorts:HighestMonth` setting, not from Admins (assumed, Q1).
3. **Topic communities are joined instantly:** no approval, no waiting list.
4. **Leaving a Monthly community stops automatic adding** (`opted_out = true`). The parent can **rejoin only a Monthly community that matches one of their children's current age**; rejoining clears the opt-out. When the child grows past it, the membership ends as usual.
5. **Members are never listed, only counted.** No endpoint returns who is in a community.
6. **Archiving:** an Admin archives a community. Everyone's membership ends, so members are no longer part of it, but **anyone can rejoin later if they want** (for a Monthly community, only with a child of the matching age). Archived communities are not suggested and are shown with an "Archived" label (assumed, Q2).

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 18 | **Browse communities:** As a member, I want to see the communities I can join. | A paged list (20 per page) with name, kind, short description, member count and whether I'm a member. Filter by kind. Monthly communities are listed, but only those matching my children show "Join" (assumed, Q3). |
| 19 | **Search:** As a member, I want to find a community by name or topic. | Case-insensitive search on name and description; at least 2 characters; results paged like the list; an empty result says so and suggests browsing. |
| 20 | **Community detail:** As a member, I want to see what a community is about before joining. | Name, kind, description, member count, created date, and my status: member, opted out, can join, or why I can't (e.g. "For parents of children aged 7 months"). Never a member list. Posts arrive in Sprint 4. |
| 21 | **Discovery:** As a parent, I want suggestions. | "Suggested for you": my children's Monthly communities I'm not in (including opted-out ones, with Rejoin), then the Topic communities with the most members that I'm not in. No archived communities. |
| 22 | **Join a Topic community:** As a member, I want to join with one tap. | Joins at once; joining again does nothing; the count goes up by one. |
| 23 | **Leave a community:** As a member, I want to leave a community I don't want. | Topic: the membership ends; I can rejoin any time. Monthly: the membership ends and I'm not added back automatically; a note explains how to rejoin. The count goes down by one. |
| 24 | **Rejoin a Monthly community:** As a parent, I want to go back to my child's age group. | Allowed only while one of my children is that age (`409 age_mismatch` otherwise); clears the opt-out. |
| 25 | **My communities:** As a member, I want to see every community I'm in. | Monthly and Topic together, with the Sprint 2 move notes for Monthly ones. Replaces "Your groups" on the dashboard. |
| 26 | **Create and edit (Admin):** As an Admin, I want to create and edit Topic communities. | Name (unique, 3–100 characters), description (up to 500). Only Admins (`403` otherwise). |
| 27 | **Archive (Admin):** As an Admin, I want to archive a community. | Ends every current membership (recorded), marks it archived; members may rejoin later. Un-archive is possible (assumed, Q2). |

## API endpoints (all under `/api/v1`)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| GET | `/communities?kind=&q=&page=&pageSize=` | signed in | Browse and search (Stories 18–19) |
| GET | `/communities/{id}` | signed in | Detail with member count and my status (Story 20) |
| GET | `/communities/suggested` | signed in | Discovery (Story 21) |
| POST | `/communities/{id}/join` | signed in | Join a Topic, or rejoin a matching Monthly (Stories 22, 24) |
| POST | `/communities/{id}/leave` | signed in | Leave; for Monthly also opts out (Story 23) |
| GET | `/users/me/communities` | signed in | Every community I'm in, with recent moves (Story 25) |
| POST / PUT | `/admin/communities` · `/admin/communities/{id}` | Admin | Create / edit a Topic community (Story 26) |
| POST | `/admin/communities/{id}/archive` · `/unarchive` | Admin | Archive or restore (Story 27) |

A community in a response: `id`, `name`, `description`, `kind`, `memberCount`, `archived`, `myStatus` (`member` / `optedOut` / `canJoin` / `notEligible`), and for Monthly `ageLabel` (e.g. "7 months"). **No response ever contains members, user ids or child details.** Errors: `404 community_not_found`, `409 age_mismatch`, `409 name_taken`. Joining or leaving twice is not an error. `GET /family/groups` stays for compatibility.

## Database changes

- **communities:** add a trigram index on `name` and `description` for search (`pg_trgm` extension), and a unique index on `lower(name)` for Topic communities. Archiving sets `archived_at` (already there); un-archiving clears it.
- **community_memberships:** no new columns. Topic joins use `source = Joined`; leaving sets `left_at` (and `opted_out` for Monthly). Add a partial index on `community_id` where `left_at is null` so member counts stay fast.
- **cohort_move_events:** also record manual joins, leaves and archive removals for Monthly communities, so "My communities" can explain changes.
- **`CohortService`:** treat archived communities as not usable (already the case) and keep skipping opted-out ones; rejoining a Monthly community clears `opted_out`.

## Questions for you

1. **Monthly communities and Admins:** Admins create communities; should they also be able to rename or describe the Monthly ones (e.g. a description for "Month 7"), or only Topic ones?
2. **Archive details:** should archived communities stay visible in the list (with an "Archived" label) so people can rejoin, or be hidden except by direct link? And can an Admin un-archive?
3. **Who can browse and join:** Parents only, or Mentors and Specialists too? Should they see Monthly communities at all?
4. **Small counts:** a count of 1 or 2 in a Monthly community could identify a family. Show "Fewer than 5" below 5 members?
5. **Joining Monthly by hand:** besides rejoining after opting out, can a parent join a Monthly community their children don't match (for example a younger age they've just left)? Assumed: no.
6. **Topic size:** any limit on how many Topic communities a parent can join?
7. **Search scope:** name and description only, or also tags or categories (e.g. Health, Sleep)?
8. **Platform:** web first again, with mobile later?
