import { useState } from 'react'
import { Link, useLocation } from 'react-router'
import { familyApi } from '../api/familyApi'
import type { DashboardChild, FamilyGroups } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { Skeleton } from '../components/Skeleton'
import { describeMove, greeting } from '../lib/dashboardText'
import { friendlyError } from '@village/client/lib/errors'
import { useLoad } from '../lib/useLoad'

// The Family Dashboard (/dashboard): their family, the journey stage of each child, and their groups.
export function FamilyDashboardPage() {
  const { user, logout } = useAuth()
  const location = useLocation()
  const notice = (location.state as { notice?: string } | null)?.notice
  const [loggingOut, setLoggingOut] = useState(false)
  const [logoutError, setLogoutError] = useState<string>()
  if (!user) return null

  const isParent = user.roles.includes('Parent')
  const name = user.profile?.displayName || user.profile?.firstName || user.email

  async function onLogout() {
    setLoggingOut(true)
    setLogoutError(undefined)
    try {
      await logout() // the route guard then sends the user to /login
    } catch (err) {
      setLogoutError(friendlyError(err))
      setLoggingOut(false)
    }
  }

  return (
    <main className="dashboard">
      <header className="dashboard-header">
        <h1>{greeting()}, {name}</h1>
        {notice && <Alert kind="success">{notice}</Alert>}
      </header>

      <div className="dashboard-grid">
        <div className="dashboard-main">
          {isParent ? <FamilySection /> : <NotAParent pendingRoles={user.pendingRoles} />}
        </div>

        <aside className="dashboard-side">
          {isParent && <GroupsSection />}

          <section className="panel" aria-labelledby="profile-heading">
            <h2 id="profile-heading">Your profile</h2>
            <p className="profile-name">{name}</p>
            <p className="muted">{user.email}</p>
            {user.roles.length > 0 && <p className="muted">{user.roles.join(', ')}</p>}
            <div className="panel-actions">
              <Link to="/profile-setup">Edit profile</Link>
              <Button type="button" variant="secondary" busy={loggingOut} busyText="Logging out…" onClick={onLogout}>
                Log out
              </Button>
            </div>
            {logoutError && <Alert kind="error">{logoutError}</Alert>}
          </section>

        </aside>
      </div>
    </main>
  )
}

function FamilySection() {
  const { data, error, loading, retry } = useLoad('dashboard', () => familyApi.getDashboard())

  return (
    <section aria-labelledby="family-heading">
      <div className="section-heading">
        <h2 id="family-heading">Your family</h2>
        {data && data.children.length > 0 && <Link to="/children/new" className="btn btn-primary">Add child</Link>}
      </div>

      {loading && <Skeleton label="Loading your family…" lines={0} cards={2} />}
      {error !== undefined && (
        <div className="stack">
          <Alert kind="error">We couldn't load your family. {friendlyError(error)}</Alert>
          <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
        </div>
      )}
      {data && data.children.length === 0 && (
        <div className="empty-state">
          <h3>Every journey starts with one</h3>
          <p>
            Add your first child, or a baby you're expecting. We'll show where they are on the journey and
            connect you with parents of children the same age.
          </p>
          <Link to="/children/new" className="btn btn-primary btn-large">Add your first child</Link>
        </div>
      )}
      {data && data.children.length > 0 && (
        <ul className="child-cards" aria-label="Your children">
          {data.children.map((c) => <ChildCard key={c.id} child={c} />)}
        </ul>
      )}
    </section>
  )
}

function ChildCard({ child }: { child: DashboardChild }) {
  const headingId = `child-${child.id}`
  return (
    <li className="child-card" aria-labelledby={headingId}>
      <div className="child-card-top">
        <div>
          <h3 id={headingId}>{child.nickname}</h3>
          <p className="child-age">{child.ageLabel}</p>
        </div>
        <Link to={`/children/${child.id}`} className="btn btn-secondary btn-small" aria-label={`Edit ${child.nickname}`}>
          Edit
        </Link>
      </div>
      {child.ageRange && <p className="badge">{child.ageRange.label}</p>}
      {child.stage ? (
        <div className="stage">
          <h4>{child.stage.name}</h4>
          <p className="muted">{child.stage.summary}</p>
          {child.stage.milestones.length > 0 && (
            <ul className="milestones" aria-label={`Milestones for ${child.stage.name}`}>
              {child.stage.milestones.map((m) => (
                <li key={m.title}>
                  <strong>{m.title}</strong>
                  <span>{m.description}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      ) : (
        <p className="muted">{child.nickname} has grown beyond the age ranges we cover.</p>
      )}
    </li>
  )
}

function GroupsSection() {
  const { data, error, loading, retry } = useLoad('groups', () => familyApi.getGroups())

  return (
    <section className="panel" aria-labelledby="groups-heading">
      <h2 id="groups-heading">Your groups</h2>
      {loading && <Skeleton label="Loading your groups…" lines={3} />}
      {error !== undefined && (
        <div className="stack">
          <Alert kind="error">We couldn't load your groups. {friendlyError(error)}</Alert>
          <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
        </div>
      )}
      {data && <GroupList groups={data} />}
    </section>
  )
}

function GroupList({ groups: { groups, recentMoves } }: { groups: FamilyGroups }) {
  const noteFor = (name: string) => recentMoves.find((m) => m.to === name)
  const leaves = recentMoves.filter((m) => !m.to)

  if (groups.length === 0 && leaves.length === 0)
    return <p className="muted">You'll join a group of parents with children the same age when you add a child.</p>

  return (
    <>
      <p className="muted">Parents with children the same age. We move you on automatically as your children grow.</p>
      <ul className="groups">
        {groups.map((g) => {
          const note = noteFor(g.name)
          return (
            <li key={g.id}>
              <Link className="group-link" to={`/communities/${g.id}`}>
                <span className="group-name">{g.name}</span>
                {note && <span className="group-note">{describeMove(note)}</span>}
              </Link>
            </li>
          )
        })}
      </ul>
      {leaves.length > 0 && (
        <ul className="group-changes" aria-label="Recent changes">
          {leaves.map((m) => <li key={`${m.from}-${m.movedOn}`}>{describeMove(m)}</li>)}
        </ul>
      )}
    </>
  )
}

function NotAParent({ pendingRoles }: { pendingRoles: string[] }) {
  return (
    <section className="panel" aria-labelledby="family-heading">
      <h2 id="family-heading">Family profiles are for parents</h2>
      <p>
        Child profiles, the family journey and age groups are part of Parent accounts. Your account doesn't have
        the Parent role, so there's nothing to show here yet.
      </p>
      {pendingRoles.length > 0 && (
        <Alert kind="success">
          Thanks for signing up as a {pendingRoles.join(' and ')}. Our team will confirm your role soon.
        </Alert>
      )}
    </section>
  )
}
