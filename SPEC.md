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
| 6 | **Child profiles:** As a parent, I want to add and manage my children's profiles so they are part of the community. | Only users with the Parent role can add them; child profiles have no email or login; first name, last name, display name and date of birth required; only the parent can view, edit or delete them; deleting the parent's account deletes them. |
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
| GET / POST | `/users/me/children` | bearer | List / add child profiles |
| PUT / DELETE | `/users/me/children/{id}` | bearer | Edit / remove a child profile |
| POST | `/users/me/children/{id}/keep` | bearer | Keep as child profile after age 10 |
| POST | `/users/me/children/{id}/upgrade` | bearer | Turn into the child's own account (age 10+) |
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
- **child_profiles:** `id` (uuid PK), `parent_user_id` (FK users, cascade delete), `first_name`, `last_name`, `display_name`, `date_of_birth`, `avatar_url` (null), `kept_after_10_at` (null), `created_at`, `updated_at`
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

# SPEC: Sprint 2: Family Profiles & Journey Engine

Scope (from `mvp.md`):
- **Frontend:** Child Profile Screen, Family Dashboard.
- **App tier:** Family Journey Service, Age Calculation Engine.
- **Backend:** Family Database, Child Profile APIs.
- **Deliverables:** Parent Profile, Child Profile, Family Dashboard.

**Exit criteria:** a Parent can create child profiles and assign age ranges.

This builds on Sprint 1:
- Children are profiles with no login, managed by one parent account (Decisions 2, 3 and 10).
- Only users with the **Parent** role may use these features (the `ParentOnly` policy).
- Sprint 1 Story 6 (child profiles) is delivered here. Story 7 (turning 10) stays as written.

Where something below depends on an open question, it's marked **(assumed, Qn)**.

## Age ranges

The age range is **calculated, not stored per child** (assumed, Q3). The Age Calculation Engine works it out from the date of birth, or from the due date for Expecting, on today's date (assumed, Q12). That way it's always current as children grow.

| Key | Label | Rule (from / until the day before) |
|-----|-------|------------------------------------|
| `expecting` | Expecting | No date of birth yet; a due date is set |
| `0-11m` | 0–11 months | Birth → 1st birthday |
| `12-35m` | 12–35 months | 1st birthday → 3rd birthday |
| `3-5y` | 3–5 years | 3rd birthday → 6th birthday |
| `6-8y` | 6–8 years | 6th birthday → 9th birthday |
| `9-12y` | 9–12 years | 9th birthday → 13th birthday |
| `13-17y` | 13–17 years | 13th birthday → 18th birthday |

Engine rules:
- **Ages are in completed years and months**, for example "2 years 3 months", or "7 months" under 1 year.
- **Birthdays on 29 February** count as 28 February in non-leap years.
- **The next range is reported with its start date**, so the dashboard can say "Moves to 3–5 years on 12 May 2027".
- **At 18 there's no range** (assumed, Q4).

## Monthly groups

Parents are placed in groups of other parents whose children are the same age. There are **41 groups**, seeded once:

| Key | Name | Who is in it |
|-----|------|--------------|
| `expecting` | Expecting | Parents with an expected baby |
| `month-0` … `month-35` | "0 months" … "35 months" (36 groups, one month each) | Parents of a child in that completed month of age |
| `3-5y` | 3–5 years | Parents of a child aged 3–5 |
| `6-8y` | 6–8 years | Parents of a child aged 6–8 |
| `9-12y` | 9–12 years | Parents of a child aged 9–12 |
| `13-17y` | 13–17 years | Parents of a child aged 13–17 |

Membership rules:
- **Each child puts the parent in exactly one group**, worked out from the child's age with the same engine as the age ranges. Parents can't join or leave these groups by hand (assumed, Q17).
- **A parent with several children is in each child's group**, for example "4 months" and "3–5 years". Two children in the same group (such as twins) mean one membership.
- **Groups follow the child's current age** (assumed, Q15). A parent moves on each **month-birthday**: a child born on 12 March moves on the 12th of every month. A child born on the 29th, 30th or 31st moves on the last day of shorter months. From 3 years old, moves happen only on the birthdays that start a new range (3, 6, 9 and 13).
- **Moves are automatic.** A daily job, and any change to a child, closes the old membership and opens the new one. History is kept (`joined_at` / `left_at`). After a move, the parent loses access to the old group (assumed, Q16).
- **Recording a birth** moves the parent from Expecting to "0 months". Once the due date has passed and no birth has been recorded, the parent stays in Expecting.
- **Removing a child** ends that child's membership straight away.
- **At 18** the membership ends, and no new group starts.
- **Only Parents are placed in groups.** What a group contains (posts, members, a group page) is built in Sprint 3 (assumed, Q18).

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 10 | **Add a child:** As a Parent, I want to add my child, or a baby we're expecting, so the app knows my family. | Parent role required (others get `403`). **Born:** first name and date of birth required; date of birth not in the future and under 18 (assumed, Q2); last name defaults to mine; display name defaults to the first name. **Expecting:** due date required, from today up to 10 months ahead; name optional, shown as "Baby" (assumed, Q1). The age range appears immediately. |
| 11 | **View a child:** As a Parent, I want to see one child's profile and where they are on the journey. | Only the managing parent can see it; anyone else gets `404`, so the profile's existence isn't revealed. It shows names, date of birth or due date, age, age range, and the next range with its start date. |
| 12 | **Edit a child:** As a Parent, I want to correct or update my child's details. | The same rules as adding. Changing the date of birth recalculates the age range at once. |
| 13 | **Record a birth:** As a Parent of an expected baby, I want to record the birth so the profile becomes my child's. | Date of birth required and not in the future; first name required. The range becomes 0–11 months. If the due date has passed, the dashboard asks "Has your baby arrived?" (assumed, Q1). |
| 14 | **Remove a child:** As a Parent, I want to remove a child profile I no longer want here. | The parent must confirm. The profile is **deleted permanently** (assumed, Q7) and disappears from the dashboard. |
| 15 | **Family dashboard:** As a Parent, I want to see my family at a glance. | Shows my display name with a link to edit my profile (the "Parent Profile" deliverable, assumed, Q14). One card per child: display name, age, age-range label, current group, and "Moves to … on …" (the next group and its date). Expecting cards show "Due in N weeks". Children are listed oldest first, with expected babies last. An empty state says "Add your first child". The "Add child" button opens the Child Profile Screen. Non-Parents see a short explanation instead (assumed, Q10). |
| 16 | **See my groups:** As a Parent, I want to see the groups I'm in and which child placed me there. | Lists each current group with its name and the child (or children) behind it, and when I'll move next. With no children, the list is empty and suggests adding a child. |
| 17 | **Move automatically:** As a Parent, I want to move to the next group as my child gets older, without doing anything. | On the child's month-birthday (or range birthday from age 3) the old membership ends and the new one starts the same day. Adding, editing, recording a birth or removing a child updates groups straight away. Moves are recorded with `joined_at` / `left_at`. No notification in Sprint 2 (assumed, Q19). |

## API endpoints (all under `/api/v1`, JSON, `ParentOnly` unless noted)

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/family` | Dashboard: the family, the parent summary, and every child with age, range and next range |
| GET / POST | `/users/me/children` | List / add a child (born or expecting), as reserved in Sprint 1 |
| GET / PUT / DELETE | `/users/me/children/{id}` | View / edit / remove a child |
| POST | `/users/me/children/{id}/born` | Record the birth of an expected baby |
| GET | `/age-ranges` | The 7 ranges with labels and boundaries (any signed-in user) |
| GET | `/users/me/groups` | My current groups, each with the children that place me there and the next move date |
| GET | `/groups` | The 41 groups with keys, names and age boundaries (any signed-in user) |

The Sprint 1 `…/keep` and `…/upgrade` endpoints (turning 10) are unchanged.

A child in a response looks like this:
- `id`, `firstName`, `lastName`, `displayName`;
- `dateOfBirth` or `dueDate`, and `status` (`expecting` or `born`);
- `age` (`years`, `months`), or null while expecting;
- `ageRange` (`key`, `label`);
- `nextAgeRange` (`key`, `label`, `startsOn`), or null;
- `group` (`key`, `name`) and `nextGroup` (`key`, `name`, `startsOn`), or null.

## Database (PostgreSQL)

**New tables:**
- **families:** `id` (uuid PK), `owner_user_id` (unique FK users, cascade delete), `name` (null, e.g. "The Lee family"), `created_at`, `updated_at`. It's created automatically when a Parent adds their first child. There's one managing parent per family, ready for a second adult later (assumed, Q8).
- **age_ranges:** a reference table seeded with the 7 ranges: `key` (PK), `label`, `sort_order`, `min_months` (null for Expecting), `max_months` (exclusive). The engine reads its boundaries from here, so labels can change without code changes.
- **groups:** a reference table seeded with the 41 monthly groups: `id` (uuid PK), `key` (unique, e.g. `month-4`), `name`, `kind` (`expecting`, `month` or `range`), `min_months` (null for Expecting), `max_months` (exclusive; `min_months + 1` for monthly groups), `sort_order`, `created_at`. Sprint 3 can add other kinds of group to this table.
- **group_memberships:** `id` (uuid PK), `group_id` (FK groups), `user_id` (FK users, cascade delete), `child_profile_id` (FK child_profiles, cascade delete), `joined_at`, `left_at` (null while current). One row per child per group, so twins give two rows but the parent sees the group once. A partial unique index on (`child_profile_id`) where `left_at` is null makes sure each child places the parent in one group at a time.

**Changes to `child_profiles`:**
- `family_id` (FK families, cascade delete) replaces `parent_user_id`. The migration creates a family for each existing parent.
- `date_of_birth` becomes **nullable**.
- New `due_date` (null). A check requires that at least one of `date_of_birth` and `due_date` is set. "Expecting" means `date_of_birth` is null.
- `first_name`, `last_name` and `display_name` become nullable, but only while expecting.
- No age or range is stored.

## Questions for you

1. **Expecting:**
   - Is a due date enough, with an optional name?
   - Is "up to 10 months ahead" the right limit?
   - How long after the due date should we ask "Has your baby arrived?" (assumed: 2 weeks)?
   - Should twins be two separate entries?
2. **Older children:** may a parent add a child aged **10–17** directly? The 9–12 and 13–17 ranges suggest yes, but Sprint 1 only requires profiles for under-10s, and lets 10+ register themselves. (Assumed: parents may add children aged 0–17, and Story 7 still prompts at 10.)
3. **Calculated or assigned:** should the age range always be calculated from the date of birth (assumed)? Or should a parent be able to pick a range without giving a date of birth, for privacy?
4. **At 18:** what happens to a child profile? (Assumed: shown as "18+" with no range, and the parent is prompted to upgrade or remove it.)
5. **Turning 10:** with ranges up to 17, should the Story 7 keep/upgrade/delete prompt at 10 stay as it is?
6. **Child details:** only names and date of birth or due date, plus a photo later? Should we deliberately **not** collect gender, health or school details? Children's data needs extra care.
7. **Removing a child:** permanent (assumed), or recoverable for 30 days?
8. **Family entity:** do you want a family **name** now? Should the family exist as its own record now (assumed), or should children stay attached directly to the parent until a second adult is supported?
9. **Who can see children:** only the managing parent (assumed)? Should Admins or Moderators have access for support?
10. **Non-Parents:**
    - Can a Mentor or Specialist who is also a parent add the Parent role themselves, or must an Admin grant it?
    - What do non-Parents see on the dashboard?
11. **The "Journey" in Sprint 2:** is it just the age range and the next range? Or should Sprint 2 also show guidance or tips per range, given that Sprint 9 lists "Family Journey Updates" in the feed?
12. **Time zone:** should birthdays and ranges change at midnight **UTC** (assumed), or in the family's local time zone?
13. **Platform:** the staffing section of `mvp.md` lists a **React Native** developer, but we've built a **React web** app. Is Sprint 2 for web, for mobile, or both?
14. **Parent Profile deliverable:** is the Sprint 1 profile enough? Or do parents need more, such as their relationship to the child (mother, father, guardian)?
15. **Current age or birth month:** should groups follow the child's **current age** (assumed, as you described), so a parent moves every month and meets new parents each time? Or should parents stay with a **birth-month group**, such as "Babies born May 2026", that grows up together?
16. **After a move:** should a parent lose access to the old group straight away (assumed)? Or keep read-only access to its posts for a while, for example 30 days?
17. **Leaving or hiding groups:** groups are automatic and can't be left (assumed). Should a parent be able to mute or hide a group, or opt out of groups altogether?
18. **Groups and the community:** Sprint 1's Decision 1 says there is one community. Are these 41 groups sections inside that community? And should Sprint 3 build the group pages, posts and member lists (assumed), so that Sprint 2 only works out membership?
19. **Notifications:** should parents be told when they move to a new group (by email or in the app)? Assumed: no notification in Sprint 2, and the dashboard shows the next move date instead.
