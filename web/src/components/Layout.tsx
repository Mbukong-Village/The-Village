import { Outlet } from 'react-router'
import { SiteHeader } from './SiteHeader'

// Form pages and Home: the site header and one centered white card.
export function Layout() {
  return (
    <>
      <SiteHeader />
      <main className="app-main">
        <div className="card">
          <Outlet />
        </div>
      </main>
    </>
  )
}

// Full-width pages (the landing page).
export function WideLayout() {
  return (
    <>
      <SiteHeader />
      <Outlet />
    </>
  )
}
