import { createContext, useContext } from 'react'
import type { Me } from '../api/types'

export interface AuthState {
  /** undefined while the first getMe() is in flight. */
  user: Me | null | undefined
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
  /** Re-read the signed-in user (e.g. after a profile update). */
  refresh(): Promise<void>
  setUser(user: Me | null): void
}

export const AuthContext = createContext<AuthState | null>(null)

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside <AuthProvider>')
  return ctx
}
