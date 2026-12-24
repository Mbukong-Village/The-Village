import { useState } from 'react'
import { Link } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { friendlyError } from '../lib/errors'

export function HomePage() {
  const { user, logout } = useAuth()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  if (!user) return null

  const name = user.profile?.displayName || user.profile?.firstName || user.email

  async function onLogout() {
    setBusy(true)
    setError(undefined)
    try {
      await logout() // the route guard then sends the user to /login
    } catch (err) {
      setError(friendlyError(err))
      setBusy(false)
    }
  }

  return (
    <div className="stack">
      <h1>Welcome, {name}!</h1>
      {user.roles.length > 0 && <p className="muted">Signed in as {user.email} · {user.roles.join(', ')}</p>}
      {user.pendingRoles.length > 0 && (
        <Alert kind="success">
          Thanks for signing up as a {user.pendingRoles.join(' and ')}. Our team will confirm your role soon.
        </Alert>
      )}
      {error && <Alert kind="error">{error}</Alert>}
      <Link to="/profile-setup">Edit your profile</Link>
      <Button type="button" variant="secondary" busy={busy} busyText="Logging out…" onClick={onLogout}>Log out</Button>
    </div>
  )
}
