import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { authApi } from '../api/authApi'
import type { Me } from '../api/types'
import { AuthContext, type AuthState } from './AuthContext'

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<Me | null | undefined>(undefined)

  const refresh = useCallback(async () => setUser(await authApi.getMe()), [])

  useEffect(() => {
    authApi.getMe().then(setUser, () => setUser(null))
  }, [])

  const value = useMemo<AuthState>(() => ({
    user,
    setUser,
    refresh,
    async login(email, password) {
      await authApi.login(email, password)
      setUser(await authApi.getMe())
    },
    async logout() {
      await authApi.logout()
      setUser(null)
    },
  }), [user, refresh])

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
