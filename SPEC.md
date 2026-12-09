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
| POST | `/auth/register` | — | Create account; returns `status` `active`, or `pending_verification` (and sends the email) when verification is required |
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
4. Sign-in is email and password only. *Changed in Sprint 3:* email verification is off by default (`Auth:RequireEmailVerification=false`), so new accounts can use the app straight away; the verify-email flow stays and is switched back on with that setting. Emails on the Admin list must still verify before they get Admin.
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

# SPEC: Sprint 3: Community Foundation (partly built)

Scope (from `mvp.md`): **Frontend:** Community List, Group Detail, Community Discovery. **App tier:** Community Logic, Membership Workflows. **Backend:** Community Service, Group APIs. **Deliverables:** Join Community, Leave Community, Browse Communities.

**Built:** browse, search, detail, suggestions, "my communities", Join and Leave (API and web), with membership events and age-range tags. **Not built yet:** the Admin endpoints (create, edit, archive, restore) (Stories 26–27). The audit log they need was built with Sprint 4 (see Sprint 4, "Database"). Answers given in review are marked **(decided)**; guesses still waiting for an answer are marked **(assumed, Qn)**.

## How Sprint 2's monthly groups become communities

They already were: Sprint 2 built the Monthly groups in the `communities` table with kind `Monthly`, so Sprint 3 needed **no rename or data migration**. Sprint 3 added:
- **Topic communities.** Eight are seeded with fixed ids and `[PLACEHOLDER]` descriptions (`Data/CommunitySeed.cs`): Sleep, Feeding and Nutrition, Potty Training, Working Parents, Starting School, Screen Time, Health and Wellbeing, Parent Self-care. Admins will create more once the Admin endpoints exist.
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
   - has a verified email (`403 EmailUnverified`; see Q1: verification is off, so no real new account can post);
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

- **`Posting:ReviewAllPosts`** (on by default; `ApiFactory` turns it off for most tests): every new post, and every edit, waits for a Moderator before anyone else sees it.
  - It's `Pending`, and only its writer sees it, marked "Awaiting review".
  - Editing an approved post sends it back and hides it again.
  - Posts awaiting review take no comments or likes (`409 PostAwaitingReview`).
- **Comments are never held by this setting.** Screening still holds flagged comments, though, with no way to approve them yet: see Q19.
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
- **Reporting.** Any member can report a post or comment with a reason (`harmful`, `harassment`, `spam`, `personal_info`, `other`) and an optional note of up to 500 characters; reporting twice changes nothing. The web app is built (web only). The `content_reports` table exists (target, reporter, reason, status, time) but has **no `note` or saved-copy column yet**: add them with the report endpoint. There's no queue for Moderators to act on reports, and no auto-hide (Q15).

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
| 40 | **Delete my account / export my data:** As a user, I want my posts handled properly. | See "Account deletion and data export". | Not built (waits for Sprint 2B/3B) |
| 41 | **Review before publishing:** As a Moderator, I want to check every post before others see it. | See "Review before publishing". | API built; screen not built |
| 42 | **Audit:** As an app owner, I want a record of every Admin and Moderator action. | Role changes, manual reconcile runs, and post approvals and rejections are recorded with who, what, to what and when, without personal details. | API built; no screen |

## API endpoints (all under `/api/v1`)

Member endpoints need the `CommunityMember` policy. A post or comment the caller can't see (unknown, deleted, someone else's awaiting review or rejected, a blocked person's, or in a community hidden from them) is `404`, so its existence isn't revealed. Hidden posts are checked before membership.

| Method | Path | Purpose | Status |
|--------|------|---------|--------|
| GET | `/communities/{id}/posts?cursor=` | Feed, newest first, 20 per page | Built |
| POST | `/communities/{id}/posts` | Create `{ body, confirmed? }`. Rate-limited | Built |
| GET / PUT / DELETE | `/posts/{postId}` | Read; edit own `{ body, confirmed? }`; delete own | Built |
| GET | `/posts/{postId}/comments?cursor=` | Comments, oldest first, 50 per page | Not built (service built) |
| POST | `/posts/{postId}/comments` | Comment `{ body, confirmed? }`. Rate-limited | Not built (service built) |
| PUT / DELETE | `/comments/{commentId}` | Edit or delete own comment | Not built (service built) |
| PUT / DELETE | `/posts/{postId}/like` | Like or unlike; returns `{ postId, likeCount, isLiked }` | Not built (service built) |
| PUT / DELETE | `/comments/{commentId}/like` | Like or unlike a comment; returns `{ commentId, likeCount, isLiked }` | Not built |
| POST | `/posts/{postId}/report` · `/comments/{commentId}/report` | Report `{ reason, note? }` | Not built |
| POST | `/posts/{postId}/block-author` · `/comments/{commentId}/block-author` | Block the author | Not built (service built) |
| GET / DELETE | `/users/me/blocks` · `/users/me/blocks/{id}` | See and undo my blocks | Not built |
| GET | `/house-rules` | `{ version, text, publishedAt, acceptedByMe }` | Not built (service built) |
| POST | `/house-rules/accept` | `{ version }`; `409 HouseRulesOutdated` if not current | Not built (service built) |
| POST | `/auth/resend-verification` | Email the signed-in user a new verification link | Not built |
| GET | `/moderation/posts?cursor=` | Review queue (`ModeratorOnly`), oldest first, 20 per page | Built |
| POST | `/moderation/posts/{postId}/approve` | `{ submittedAt }`; returns `{ postId, status: "published" }` | Built |
| POST | `/moderation/posts/{postId}/reject` | `{ submittedAt, reason? }`; returns `{ postId, status: "rejected" }` | Built |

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
- **post_comments:** `id`, `post_id`, `author_id`, `body` (≤ 1,000), `status`, `created_at`, `edited_at`, `deleted_at`, `xmin`.
- **post_likes:** primary key (`post_id`, `user_id`), `created_at`. Comment likes need a `comment_likes` table (not built).
- **house_rules** (`version`, `text`, `published_at`; version 1 seeded as `[PLACEHOLDER]`) and **house_rules_acceptances** (primary key `user_id`, `version`).
- **user_blocks:** primary key (`blocker_id`, `blocked_id`), `created_at`.
- **content_reports:** `id`, `target_type` (`Post` / `Comment`), `target_id`, `reporter_id` (null once the reporter's account is deleted), `reason`, `status` (`Open` / `Actioned` / `Dismissed`), `created_at`; an index on open reports. `note` and a saved copy of the text are still to add.
- **audit_log:** `id`, `actor_id` (set to null if the account is deleted, so entries outlive it), `action` (`user.roles.changed`, `cohorts.reconcile.run`, `post.approved`, `post.rejected`), `target_type`, `target_id`, `details` (jsonb: ids, role names and counts only), `created_at`; indexes on `created_at`, (`target_type`, `target_id`) and `actor_id`. Entries are saved in the same transaction as the action, except the manual reconcile run, whose entry is written after the run.

## Account deletion and data export (not built)

Waiting for the Sprint 2B/3B spec (decided: don't build until it's written). The proposal stands:
- **Deleting an account:**
  - removes the person's likes, house-rules acceptances and blocks, both ways;
  - hard-deletes their comments, and their posts with every comment on them;
  - keeps reports they made, with no reporter.

  Q16 asks whether to keep posts as "Former member" instead.
- **Data export:** everything they wrote or did, as JSON (their posts, comments, likes, acceptances, reports made and blocks), and never other people's text or who liked their posts.

## Planned (agreed, not built)

Registration never asks for an invite code (decided: invite codes were dropped).

- **Community Team posts:**
  - One "Community Team" system account that can't sign in owns them (decided). Members never learn which Admin wrote one; the audit log records the Admin.
  - They're published at once, labelled `isTeam: true` with a "Community Team" badge, and can be reported but not blocked.
  - An Admin endpoint publishes one in any active community.
- **Starter posts:** `dotnet run --project Api -- seed-starter-posts` adds three `[PLACEHOLDER]` Community Team posts to each Topic community. Running it again adds nothing.
- **Screens:**
  - `/moderation` (Moderators and Admins): the review queue with Approve and Reject.
  - `/admin` (Admins): "Post as Community Team".
  - Writers see "Awaiting review" or "Not approved".
- **Notification bell (decided, minimal):** "someone commented on your post", not for your own comments or between people who've blocked each other. Unread count in the header; opening one opens the post. No email, push or settings (those wait for Sprint 2B/3B).
- **The remaining member endpoints** in the table above, then a live check of the posting pages against the real API.

## Questions for you

1. **Unverified emails:** verification is off (`Auth:RequireEmailVerification`), so every real new account is unverified and can't post, comment or like. Turn verification on (needs real email from Azure Communication Services), or drop the rule for testing?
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
14. **Sprint 3B:** reporting, screening and blocking basics are built as above. The moderation console and IPersonalDataProvider wait for your Sprint 2B/3B spec.
15. **Auto-hide:** hide a post or comment automatically after 3 reports from different people, until a Moderator decides?
16. **Account deletion:** delete the person's posts (with everyone's comments on them), or keep them as "Former member"?
17. **Moderators reading:** must Moderators be members to read a community's posts outside the review queue? Assumed: they see posts only through the queue (and later, reports).
18. **Monthly privacy:** in a Monthly community a display name appears next to a child's age group. Acceptable, or show initials there?
19. **Flagged comments:** screening still holds flagged comments, but you decided comments never wait and nothing can approve them. Publish them at once (a) marked for Moderators to look at later, or (b) unmarked?
20. **Rejected posts:** keep them indefinitely (now), or remove them like deleted posts after 30 days?
21. **Small choices made without asking (assumed):**
    - the five report reasons, and a 500-character note;
    - "Village member" for people with no display name;
    - comment paging with `?cursor=`, the same as the feed;
    - Admins review posts as well as Moderators.
