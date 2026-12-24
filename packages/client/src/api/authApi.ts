import type { AccountExport, Me, RegisterRequest, RegisterResult, UpdateProfileRequest } from './types'

// Everything the apps need from the auth API. Methods reject with ApiError.
export interface AuthApi {
  register(req: RegisterRequest): Promise<RegisterResult>
  verifyEmail(userId: string, token: string): Promise<void>
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
  /** The signed-in user, or null when signed out. */
  getMe(): Promise<Me | null>
  updateProfile(req: UpdateProfileRequest): Promise<Me>
  forgotPassword(email: string): Promise<void>
  /** Emails the signed-in user a new verification link. (API endpoint still to build, SPEC.md Sprint 4.) */
  resendVerification(): Promise<void>
  resetPassword(email: string, token: string, newPassword: string): Promise<void>
  /**
   * Deletes the signed-in account at once, after its password (SPEC.md "Account deletion and data export").
   * Rejects with ApiError: PasswordIncorrect (400), LockedOut (429), AdminListed (409), StorageUnavailable (503).
   */
  deleteAccount(password: string): Promise<void>
  /** "Download my data": the signed-in person's own data as JSON. RateLimited (429) after one an hour. */
  exportData(): Promise<AccountExport>
}
