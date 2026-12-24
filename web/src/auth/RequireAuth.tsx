import { Navigate, Outlet, useLocation } from 'react-router'
import { Skeleton } from '../components/Skeleton'
import { useAuth } from './AuthContext'

// Signed-out users go to /login (and come back afterwards); users who haven't finished
// their profile go to /profile-setup first (SPEC.md story 5).
export function RequireAuth() {
  const { user, accountDeleted } = useAuth()
  const location = useLocation()

  if (user === undefined) return <Skeleton />
  if (user === null && accountDeleted) return <Navigate to="/" replace />
  if (user === null) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  if (!user.profileComplete && location.pathname !== '/profile-setup')
    return <Navigate to="/profile-setup" replace />
  return <Outlet />
}

// Pages for signed-out users (landing, login, register, …) send signed-in users on: back to
// the page that sent them to /login, or /home (the video feed).
export function RedirectIfSignedIn() {
  const { user } = useAuth()
  const location = useLocation()
  if (user === undefined) return <Skeleton />
  if (user) {
    const from = (location.state as { from?: string } | null)?.from
    return <Navigate to={from && from !== '/login' ? from : '/home'} replace />
  }
  return <Outlet />
}
