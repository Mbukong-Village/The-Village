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
- **one_time_tokens:** `id`, `user_id`, `purpose` (verify_email / reset_password / set_password), `token_hash`, `expires_at`, `used_at`

## Decisions

1. One community: the app is the village. There is no village entity, and roles are app-wide.
2. Roles are Parent, Mentor, Specialist, Moderator and Admin. Users pick Parent, Mentor or Specialist at sign-up; Mentor and Specialist need Admin approval. Only Parents manage child profiles; children have no login.
3. Anyone under 10 (by date of birth) must be a child profile under a parent.
4. Sign-in is email and password only, and email must be verified before login.
5. Identity is our own: ASP.NET Core Identity (no Entra External ID), using its built-in cookie for web and its bearer/refresh tokens for mobile. Tokens are opaque (Data Protection), not JWTs, so production needs a shared, persisted Data Protection key ring.
6. Tokens: access 15 min, refresh 14 days. Lockout: 15 min after 5 failed logins. Password: 8+ characters with an uppercase letter, a lowercase letter, a digit and a symbol.
7. Stack: Azure Database for PostgreSQL (EF Core + Npgsql); Azure Communication Services for email.
8. Clients: web now, mobile later.
9. At 10, the parent chooses to keep, upgrade or delete the child profile.
10. One managing parent per family: each child profile has exactly one parent account. Other adults can have their own accounts but no access to the children.
11. Admins are chosen by the app owners and team only: the `Admin:Emails` config list (Azure app settings in production). On startup the API gives Admin to verified users on the list and removes it from everyone else. Role changes reach web sessions within about a minute and mobile access tokens within 15 minutes.
