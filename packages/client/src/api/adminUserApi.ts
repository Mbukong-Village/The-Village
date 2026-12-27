import type { UserPage, UserQuery, UserStatusChange } from './types'

// Managing people (SPEC.md Sprint 1, "API endpoints"). Methods reject with ApiError (title = code):
// 401 signed out; 403 forbidden (listing and resets are Admin-only; status changes Moderator or Admin),
// CannotChangeOwnStatus, CannotSuspendAdmin; 404 for unknown people and the system accounts;
// 409 EmailNotVerified; 429 TooManyResets; 400 with fieldErrors (q, status, reason).
export interface AdminUserApi {
  /** Admins: people oldest first; q finds part of an email or display name, status filters. */
  listUsers(query?: UserQuery): Promise<UserPage>
  /** Moderators and Admins: suspend or lift. The reason (1–500 characters) goes only into the audit log. */
  setUserStatus(id: string, status: 'suspended' | 'active', reason: string): Promise<UserStatusChange>
  /** Admins: email the person a reset link (to their own email only). At most 3 per person an hour. */
  sendPasswordReset(id: string): Promise<void>
}
