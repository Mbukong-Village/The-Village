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

**Built:** browse, search, detail, suggestions, "my communities", Join and Leave (API and web), with membership events and age-range tags. **Not built yet:** the Admin endpoints (create, edit, archive, restore) and the audit log (Stories 26–27). Answers given in review are marked **(decided)**; guesses still waiting for an answer are marked **(assumed, Qn)**.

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
| 20 | **Community detail:** As a member, I want to see what a community is about before joining. | Name, kind, description, age tags, member count and my status: member, opted out (Rejoin), can join, or why I can't (e.g. "For parents of children aged 7 months"). Monthly communities explain: "You are added automatically as your child grows. If you leave, we will not add you again." Never a member list. An empty "Posts" panel is marked for Sprint 4. Unknown or archived: "This community isn't available". | Built |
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
- **To build with the Admin endpoints:** an `audit_log` table for Admin actions (community create, edit, archive, restore; also role changes and the manual reconcile run).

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

# SPEC: Sprint 4: Community Posting System (not built)

Scope (from `mvp.md`): **Frontend:** Post Feed, Comments, Reactions. **App tier:** Post Rules, Engagement Rules. **Backend:** Posts, Comments, Reactions. **Deliverables:** Create Post, Comment, Like, Share; first user testing begins.

Nothing in this section is built. It builds on Sprint 3's communities and memberships. Guesses waiting for an answer are marked **(assumed, Qn)** and listed at the end.

## Post rules

1. **Members only.** Only a **current member** of a community (a membership with no `left_at`) can read its posts, post, comment or like. Everyone else gets no post content at all. Sprint 3's visibility still applies first: archived communities, and Monthly communities for non-parents, are `404 community_not_found`.
2. **Losing membership means losing access.** Leaving a community, opting out of a Monthly one, or being moved on to the next month by the daily job ends access to that community's posts at once. What the person already posted stays (assumed, Q5).
3. **Text only.** A post is a body of 1–2,000 characters and a comment 1–1,000 characters, after trimming (assumed, Q2). No images, video, files, polls or formatting. Markup is shown as typed, never rendered.
4. **Links are plain text.** A URL in a post or comment is shown as typed: no preview, no embed, and it isn't made clickable (assumed, Q3).
5. **One level of comments.** Comments belong to a post; a comment can't have replies.
6. **Who can post.** Posting, commenting and liking all need a person who:
   - holds a community role (the Sprint 3 `CommunityMember` policy);
   - is a current member of the community;
   - has an account that isn't `suspended`;
   - has a verified email (`email_verified_at` is set). See Q1: verification is currently off, so this rule blocks every new account until it's turned back on;
   - has accepted the **current** house rules.

   Reading needs only rules 1 and 6's first two points (assumed, Q4). A refusal gives `403` with a code that says why: `account_suspended`, `email_unverified` or `house_rules_not_accepted`. The web app explains the fix: for example "Verify your email to post", or "Read and accept the house rules".
7. **House rules.** There's one current version of the house rules text (placeholder until the content team writes it). Accepting it records the version and the time. Publishing a new version means everyone must accept again before they next post, comment or like. Only Admins publish a version (assumed, Q6).
8. **Authors are shown by display name.** Posts and comments show the author's profile display name, their role label if they're a Mentor or Specialist (assumed, Q7), and the time. They never show emails, user ids or child details. This is the first place one member can see another member's name, so it relaxes Sprint 3's "members are never listed" rule for people who post. Member lists still don't exist.
9. **Editing.** Only the author can edit their own post or comment, at any time. An edited one shows "Edited". Only the latest text is kept, except where a report has saved a copy (see "Reporting, screening and blocking").
10. **Deleting.**
    - The author can delete their own post or comment; Moderators and Admins can delete any post or comment through the moderation tools.
    - Deleting a post removes it, with its comments and likes, from every view.
    - Deleting a comment removes it from the thread and lowers the count.
    - Deletion is soft (`deleted_at`, `deleted_by`) so reports and audits still work. The text is erased after 30 days (assumed, Q8).
    - When a Moderator or Admin deletes something, it goes in the audit log.
11. **Never logged.** Post and comment text, like nicknames, never appears in logs or error messages.
12. **Rate limits (per user):** 10 posts an hour, 60 comments an hour, 120 likes or unlikes a minute (assumed, Q9). Configured as `RateLimits:PostsPerHour`, `RateLimits:CommentsPerHour` and `RateLimits:LikesPerMinute`.

## Engagement rules

1. **Like is the only reaction.** A person likes a post once at most. Liking again does nothing, and unliking removes the like. Comments can't be liked (assumed, Q10).
2. **Counts, not names.** A post shows `likeCount`, `commentCount` and `likedByMe`. Nobody can see who liked a post, not even its author.
3. **Feed order.** Newest post first, 20 at a time, with a "Load more" cursor. Comments are oldest first, 50 at a time. There's no ranking, pinning or "trending" in Sprint 4.
4. **Share copies an in-app link.**
   - Share copies `https://<app>/communities/{communityId}/posts/{postId}` to the clipboard. On phones, it opens the system share sheet if there is one.
   - Only a current member can open the link. A signed-out visitor logs in first.
   - A signed-in non-member sees the community page with "Only members can see this post" and a Join button if they can join; the post's text is never sent to them (assumed, Q11).
   - There are no public links, no share counts and no sharing to other communities.
5. **No notifications** in Sprint 4. Authors aren't told about likes or comments (assumed, Q12).

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 28 | **Read the feed:** As a member, I want to see a community's posts. | The community page's Posts panel (the Sprint 3 placeholder) lists posts newest first, with the author's display name, the time, the text, and like and comment counts; "Load more" gets the next 20. An empty feed says so and invites the first post. Non-members see "Only members can see posts" and Join if they can join. |
| 29 | **Read a post:** As a member, I want to open a post and its comments. | `/communities/{id}/posts/{postId}` shows the post and its comments, oldest first. A deleted or unknown post: "This post isn't available". |
| 30 | **Create a post:** As a member, I want to start a conversation. | A text box (1–2,000 characters with a counter) and Post. The post appears at the top of the feed at once. If I can't post, the box is replaced by the reason and how to fix it (rule 6). |
| 31 | **Edit a post:** As the author, I want to fix a mistake. | Edit is only on my own posts; same limits as creating; "Edited" appears after saving; Cancel discards the change. |
| 32 | **Delete a post:** As the author, I want to remove what I wrote. | A confirmation says the post and its comments will be removed; afterwards it's gone from the feed and its link says "This post isn't available". |
| 33 | **Comment:** As a member, I want to reply to a post. | A text box under the post (1–1,000 characters); the comment appears at the end at once and the count goes up. Comments have no Reply button (one level). |
| 34 | **Edit or delete a comment:** As the author, I want to change or remove my comment. | Same as posts: only my own, "Edited" after editing, a confirmation before deleting, and the count goes down. |
| 35 | **Like:** As a member, I want to show I appreciate a post. | One tap likes and the count goes up; another tap unlikes. Both update at once and roll back with a message if the request fails. |
| 36 | **Share:** As a member, I want to send a post to another member. | Share copies the in-app link and says "Link copied. Only members of {community} can open it." |
| 37 | **Accept the house rules:** As a member, I want to know the rules before I post. | The first time I try to post, comment or like, the house rules open with "I agree". Agreeing records the version; until then I can still read. A new version asks again. |
| 38 | **Report a post or comment:** As a member, I want to flag something harmful. | See "Reporting, screening and blocking". |
| 39 | **Block someone:** As a member, I want to stop seeing a person. | See "Reporting, screening and blocking". |
| 40 | **Delete my account / export my data:** As a user, I want my posts handled properly. | See "Account deletion and data export". |

## API endpoints (all under `/api/v1`)

All of these need the `CommunityMember` policy, and a current membership in the community the post belongs to. A post or comment in a community the caller can't see is `404`, the same as an unknown one, so existence isn't revealed. A community the caller can see but isn't a member of is `403 not_a_member`.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/communities/{id}/posts?before=` | Feed, newest first, 20 per page (`before` is the cursor from the last page) (Story 28) |
| POST | `/communities/{id}/posts` | Create a post `{ body }` (Story 30). Rate-limited |
| GET | `/posts/{postId}` | One post (Story 29) |
| PUT | `/posts/{postId}` | Edit own post `{ body }` (Story 31) |
| DELETE | `/posts/{postId}` | Delete own post (Story 32); Moderators and Admins use the moderation tools |
| GET | `/posts/{postId}/comments?after=` | Comments, oldest first, 50 per page (Story 29) |
| POST | `/posts/{postId}/comments` | Comment `{ body }` (Story 33). Rate-limited |
| PUT / DELETE | `/comments/{commentId}` | Edit or delete own comment (Story 34) |
| PUT / DELETE | `/posts/{postId}/like` | Like or unlike; both safe to repeat (Story 35). Rate-limited |
| POST | `/posts/{postId}/report` · `/comments/{commentId}/report` | Report `{ reason, note? }` (Story 38) |
| POST / DELETE | `/posts/{postId}/block-author` · `/comments/{commentId}/block-author` | Block or unblock the author without revealing their id (Story 39) |
| GET | `/users/me/blocks` · DELETE `/users/me/blocks/{blockId}` | See and undo my blocks (display names only) |
| GET | `/house-rules` | The current house rules `{ version, text, publishedAt, acceptedByMe }` (Story 37) |
| POST | `/house-rules/accept` | Accept a version `{ version }`; `409 house_rules_outdated` if it isn't the current one |
| GET | `/users/me` | Gains `canPost` and `cannotPostReason` (`account_suspended` / `email_unverified` / `house_rules_not_accepted` / `null`) |
| POST | `/admin/house-rules` | Admin: publish a new version (audited) |

A post in a response: `id`, `communityId`, `author` `{ displayName, roleLabel }`, `isMine`, `body`, `createdAt`, `editedAt`, `likeCount`, `commentCount`, `likedByMe`. A comment: `id`, `postId`, `author`, `isMine`, `body`, `createdAt`, `editedAt`. **No response contains user ids, emails, child details or who liked something.**

Errors: `400` validation (`body` empty or too long), `403 not_a_member`, `403 account_suspended`, `403 email_unverified`, `403 house_rules_not_accepted`, `403 not_author` (editing or deleting someone else's), `404 community_not_found`, `404 post_not_found`, `404 comment_not_found`, `422 content_rejected` (screening, below), `429` rate limit.

## Database (PostgreSQL)

- **posts:** `id` (uuid PK), `community_id` (FK), `author_id` (FK users), `body` (text, ≤ 2,000), `created_at`, `edited_at`, `deleted_at`, `deleted_by` (FK users, null unless deleted), `screening_status` (`passed` / `held` / `rejected`), `xmin` row version. Index on (`community_id`, `created_at` desc, `id`) where `deleted_at is null`, for the feed.
- **post_comments:** `id`, `post_id` (FK), `author_id`, `body` (≤ 1,000), `created_at`, `edited_at`, `deleted_at`, `deleted_by`, `screening_status`. Index on (`post_id`, `created_at`, `id`) where `deleted_at is null`.
- **post_likes:** `post_id`, `user_id`, `created_at`; primary key (`post_id`, `user_id`), so liking twice is safe.
- **Counts:** `like_count` and `comment_count` columns on `posts`, updated in the same transaction as the like or comment (assumed, Q13; the alternative is counting on every read).
- **house_rules:** `version` (int PK), `text`, `published_at`, `published_by`.
- **house_rule_acceptances:** `user_id`, `version`, `accepted_at`; primary key (`user_id`, `version`).
- **content_reports**, **user_blocks:** see the next section.
- **audit_log:** the table planned for the Sprint 3 Admin endpoints; Sprint 4 adds Moderator and Admin deletions and new house rules versions.

## Reporting, screening and blocking ("Sprint 3B")

"Sprint 3B" isn't in `mvp.md` or this SPEC. Reporting and moderation are in `mvp.md`'s Sprint 12 (Reporting Screens, Moderator Console, Azure Content Safety). So this section says how Sprint 4 content **will** work with them, and what Sprint 4 builds so they fit later (assumed, Q14).

- **Reporting.**
  - Any member can report a post or comment, giving a reason (`harmful`, `harassment`, `spam`, `personal_info`, `other`) and an optional note of up to 500 characters.
  - Reporting the same thing twice does nothing.
  - The reporter is never shown to the author.
  - A report keeps a copy of the text as it was when reported (`content_reports`: `id`, `target_type`, `target_id`, `reporter_id`, `reason`, `note`, `snapshot`, `created_at`, `status` `open` / `actioned` / `dismissed`, `handled_by`, `handled_at`).
  - Content isn't hidden automatically. Hiding after 3 reports from different people waits for your answer (Q15).
  - Moderators and Admins review reports and delete content. Sprint 4 builds a minimal list of open reports for them, and the full console stays in Sprint 12.
- **Screening.**
  - Every new or edited post and comment passes through one `IContentScreen` check before it's saved.
  - In Sprint 4 the check is a simple stand-in: a word list plus checks for long digit runs and emails, to catch phone numbers and addresses.
  - Possible results:
    - `passed`: the content is published;
    - `held`: saved but hidden from others until a Moderator approves it, and the author sees "Waiting for review";
    - `rejected`: `422 content_rejected`, with a plain-language reason and nothing saved.
  - Azure Content Safety replaces the stand-in in Sprint 12, behind the same interface.
- **Blocking.**
  - A member blocks another person from one of that person's posts or comments, so no user id is ever revealed.
  - Blocking hides, in both directions and in every community, each person's posts and comments from the other.
  - Blocked people aren't told.
  - Counts still include everything, so a blocked person's like still counts.
  - Blocks are undone from "My blocks". `user_blocks`: `blocker_id`, `blocked_id`, `created_at`; primary key (`blocker_id`, `blocked_id`).
  - Blocking doesn't remove anyone from a community.

## Account deletion and data export

Neither is specified yet for any sprint, and account deletion is mentioned only in Sprint 1 Story 6 ("deleting the parent's account deletes them"). These rules say what happens to Sprint 4 data when they're built (assumed, Q16).

- **Deleting an account:**
  - removes the person's likes, house-rules acceptances and blocks, in both directions;
  - **hard-deletes** their comments;
  - **hard-deletes** their posts together with every comment on them, including other people's;
  - leaves reports they made in place, but with no reporter;
  - keeps reports about their content only as the saved copy, for up to 90 days, then deletes it.

  The other choice is to keep posts as "Former member" (Q16).
- **Data export** includes everything the person wrote or did:
  - their posts and comments: community name, text, created and edited times, deleted ones included until they're erased;
  - their likes (community name and post time, not the post's text);
  - their house-rules acceptances, reports they made (reason, note, time) and blocks (display name, time).

  It never includes other people's text, names of people who liked their posts, or reports made about them. The format is JSON, alongside the account, profile and family data.

## Questions for you

1. **Unverified emails:** email verification is off, so every new account is unverified and couldn't post. Turn verification back on before Sprint 4 (needs real email from Azure Communication Services), or drop this rule for now?
2. **Length limits:** posts 1–2,000 characters and comments 1–1,000. Right?
3. **Links:** shown as text and not clickable, or clickable (opening outside the app with a warning)?
4. **Reading:** can someone who hasn't accepted the house rules, or whose email isn't verified, still read posts? Assumed: yes, only posting, commenting and liking are blocked.
5. **After leaving:** do a person's posts stay when they leave a community or are moved on to the next month? Can they still edit or delete them without being a member? Assumed: posts stay, and the person can't see, edit or delete them again unless they rejoin (or delete their account).
6. **House rules:** who writes the text, and who can publish a new version (Admins only)?
7. **Role labels:** show "Mentor" or "Specialist" next to those authors' names?
8. **Deleted content:** erase the text 30 days after deletion?
9. **Rate limits:** 10 posts an hour, 60 comments an hour and 120 likes a minute per user. Right?
10. **Liking comments:** posts only, or comments too?
11. **Share for non-members:** show "Only members can see this post" on the community page, or a plain "not found" that doesn't confirm a post exists?
12. **Notifications:** none in Sprint 4?
13. **Counts:** store like and comment counts on the post (fast) or count each time (simpler)?
14. **Sprint 3B:** what did you mean by Sprint 3B? Is it a sprint you want added between 3 and 4 for reporting, screening and blocking, or should these wait for Sprint 12 as in `mvp.md`? This section assumes Sprint 4 builds the reporting and blocking basics and a stand-in screen.
15. **Auto-hide:** hide a post or comment automatically after 3 reports from different people, until a Moderator decides?
16. **Account deletion:** delete the person's posts (with everyone's comments on them), or keep them as "Former member"? And when are account deletion and data export themselves to be built?
17. **Moderators reading:** must Moderators be members to read a community's posts, or can they read any community's posts while reviewing reports? Assumed: only the reported item and its post, through the report.
18. **Monthly privacy:** in a Monthly community a post shows a name next to a child's age in months. Is that acceptable, or should Monthly posts show only a first name or initials?
