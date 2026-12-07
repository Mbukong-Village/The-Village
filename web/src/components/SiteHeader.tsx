import { Link } from 'react-router'
import { useAuth } from '../auth/AuthContext'

export function SiteHeader() {
  const { user } = useAuth()
  return (
    <header className="site-header">
      <Link to="/" className="wordmark">The Village</Link>
      {user === null && (
        <nav className="site-nav" aria-label="Account">
          <Link to="/login">Log in</Link>
          <Link to="/register" className="btn btn-primary btn-small">Join</Link>
        </nav>
      )}
    </header>
  )
}
