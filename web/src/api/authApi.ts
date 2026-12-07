import type { Me, RegisterRequest, UpdateProfileRequest } from './types'
import { stubAuthApi } from './stubAuthApi'

// Everything the web app needs from the auth API. Methods reject with ApiError.
export interface AuthApi {
  register(req: RegisterRequest): Promise<void>
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
  /** The signed-in user, or null when signed out. */
  getMe(): Promise<Me | null>
  updateProfile(req: UpdateProfileRequest): Promise<Me>
  forgotPassword(email: string): Promise<void>
  resetPassword(email: string, token: string, newPassword: string): Promise<void>
}

// The single swap point: replace the stub with an HTTP client for /api/v1 when the API is wired in.
export const authApi: AuthApi = stubAuthApi
