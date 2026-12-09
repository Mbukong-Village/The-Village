import { Link, NavLink } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { canReview, isAdmin } from '../lib/staff'

export function SiteHeader() {
  const { user } = useAuth()
  return (
    <header className="site-header">
      <Link to="/" className="wordmark">The Village</Link>
      {user && (
        <nav className="site-nav" aria-label="Main">
          <NavLink to="/home">Home</NavLink>
          <NavLink to="/communities">Communities</NavLink>
          {canReview(user) && <NavLink to="/moderation">Review</NavLink>}
          {isAdmin(user) && <NavLink to="/admin">Admin</NavLink>}
        </nav>
      )}
      {user === null && (
        <nav className="site-nav" aria-label="Account">
          <Link to="/login">Log in</Link>
          <Link to="/register" className="btn btn-primary btn-small">Join</Link>
        </nav>
      )}
    </header>
  )
}
