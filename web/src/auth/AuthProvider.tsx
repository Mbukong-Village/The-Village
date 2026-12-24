import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { authApi } from '../api/authApi'
import type { Me } from '@village/client/api/types'
import { friendlyError } from '@village/client/lib/errors'
import { AuthContext, type AuthState } from './AuthContext'

// Loads the signed-in user once. A failure other than "signed out" (getMe returns null for a 401)
// means the API couldn't be reached: show that, with Try again, rather than the login page.
export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<Me | null | undefined>(undefined)
  const [loadError, setLoadError] = useState<unknown>()
  const [attempt, setAttempt] = useState(0)
  const [accountDeleted, setAccountDeleted] = useState(false)

  useEffect(() => {
    authApi.getMe().then(setUser, setLoadError)
  }, [attempt])

  const value = useMemo<AuthState>(() => ({
    user,
    setUser,
    accountDeleted,
    accountWasDeleted() {
      setAccountDeleted(true)
      setUser(null)
    },
    async login(email, password) {
      await authApi.login(email, password)
      setAccountDeleted(false)
      setUser(await authApi.getMe())
    },
    async logout() {
      await authApi.logout()
      setUser(null)
    },
  }), [user, accountDeleted])

  if (loadError !== undefined)
    return (
      <main className="app-main">
        <div className="card stack" role="alert">
          <h1>We can't reach The Village</h1>
          <p>{friendlyError(loadError)}</p>
          <button type="button" className="btn btn-primary" onClick={() => { setLoadError(undefined); setAttempt((a) => a + 1) }}>
            Try again
          </button>
        </div>
      </main>
    )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}
