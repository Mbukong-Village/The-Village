# SPEC — Sprint 1: Authentication & User Management

Scope: Sprint 1 of `mvp.md`. Sprint 0 constraints: Azure hosting, Terraform-managed infra, all calls routed through the API Gateway.
**Exit criteria:** a user can create an account, log in, and log out.

## User stories

| # | Story | Acceptance criteria |
|---|-------|---------------------|
| 1 | **Register:** As a visitor, I want to create an account with email and password so I can use the app. | Email is unique; password ≥ 8 chars; a verification email is sent; the account stays `pending` until verified. |
| 2 | **Login:** As a member, I want to log in so I can reach my account. | Correct credentials return an access token and a refresh token; a wrong password gives a generic error; 5 failures lock the account for 15 min. |
| 3 | **Logout:** As a member, I want to log out so no one else can use my session. | The refresh token is revoked; the client discards its tokens; protected calls then return 401. |
| 4 | **Forgot password:** As a member, I want to reset a forgotten password by email. | The response is the same whether or not the email exists; the link is single-use and expires in 30 min; a reset revokes all sessions. |
| 5 | **Profile setup:** As a new member, I want to complete my profile after first login so others know who I am. | Required fields saved; `profile_completed_at` is set; the user is sent to setup until it's done; the profile can be edited later. |

## Roles (proposed)

- **Member:** the default once email is verified. Manages their own account and profile.
- **Moderator:** Member rights, plus can view users and suspend or unsuspend them.
- **Admin:** everything, including assigning roles and managing the role list.
- *Unverified* is an account status, not a role: the user can log in only to verify their email.

## API endpoints (all under `/api/v1`, JSON)

| Method | Path | Auth | Purpose |
|--------|------|------|---------|
| POST | `/auth/register` | — | Create account, send verification email |
| POST | `/auth/verify-email` | — | Confirm email with a token |
| POST | `/auth/login` | — | Return access token (15 min) and refresh token (14 days) |
| POST | `/auth/refresh` | refresh | Rotate tokens |
| POST | `/auth/logout` | bearer | Revoke refresh token |
| POST | `/auth/forgot-password` | — | Email a reset link |
| POST | `/auth/reset-password` | — | Set a new password with a token |
| GET / PUT | `/users/me` | bearer | Read / update own account and profile |
| GET | `/users` · `/users/{id}` | Mod, Admin | List / view users |
| PATCH | `/users/{id}/status` | Mod, Admin | Suspend or activate |
| GET | `/roles` | Admin | List roles |
| PUT | `/users/{id}/roles` | Admin | Replace a user's roles |

## Database tables

- **users:** `id` (uuid PK), `email` (unique), `password_hash`, `status` (pending / active / suspended), `email_verified_at`, `failed_logins`, `locked_until`, `last_login_at`, `created_at`, `updated_at`
- **profiles:** `user_id` (PK, FK users), `first_name`, `last_name`, `display_name`, `phone`, `avatar_url`, `bio`, `profile_completed_at`, `updated_at`
- **roles:** `id`, `name` (unique), `description`
- **user_roles:** `user_id`, `role_id` (composite PK), `granted_by`, `granted_at`
- **refresh_tokens:** `id`, `user_id`, `token_hash`, `expires_at`, `revoked_at`, `created_at`
- **one_time_tokens:** `id`, `user_id`, `purpose` (verify_email / reset_password), `token_hash`, `expires_at`, `used_at`

## Assumptions: questions for you

1. What is a "village"? Is there a village or community entity in Sprint 1, and can a user belong to more than one? If so, roles may need to be per village.
2. Are Member / Moderator / Admin the right roles? Are any others needed, such as an organiser or a parent/child account?
3. Email and password only, or do you also want Google/Apple sign-in or phone (SMS) login?
4. Should we build our own auth, or use Azure Entra External ID (B2C) for identity?
5. Which profile fields are required, and is a photo needed at setup?
6. Is email verification required before login in the MVP?
7. Are the token lifetimes (15 min / 14 days) and the lockout rule acceptable?
8. Which database: Azure SQL or PostgreSQL? Which email provider: SendGrid or Azure Communication Services?
9. Is the client a web app, a mobile app, or both? This changes how tokens are stored.
