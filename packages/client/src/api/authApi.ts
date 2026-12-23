import type { Me, RegisterRequest, RegisterResult, UpdateProfileRequest } from './types'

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
}
