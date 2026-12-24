import { Link, Outlet } from 'react-router'

export function Layout() {
  return (
    <>
      <header className="app-header">
        <Link to="/" className="brand">The Village</Link>
      </header>
      <main className="app-main">
        <div className="card">
          <Outlet />
        </div>
      </main>
    </>
  )
}
