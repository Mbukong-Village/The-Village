import { createContext, useContext } from 'react'
import type { Me } from '@village/client/api/types'

export interface AuthState {
  /** undefined while the first getMe() is in flight. */
  user: Me | null | undefined
  login(email: string, password: string): Promise<void>
  logout(): Promise<void>
  setUser(user: Me | null): void
  /** True once the account was deleted in this visit: signed-out pages show a goodbye note instead of the login page. */
  accountDeleted: boolean
  /** Signs out after DELETE /users/me succeeded. */
  accountWasDeleted(): void
}

export const AuthContext = createContext<AuthState | null>(null)

export function useAuth(): AuthState {
  const ctx = useContext(AuthContext)
  if (!ctx) throw new Error('useAuth must be used inside <AuthProvider>')
  return ctx
}
