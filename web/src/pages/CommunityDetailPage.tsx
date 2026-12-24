import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { communityApi } from '../api/communityApi'
import { ApiError, type Community } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { CommunitiesClosed } from '../components/CommunitiesClosed'
import { canUseCommunities } from '../lib/communityAccess'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { PostFeed } from '../components/PostFeed'
import { Skeleton } from '../components/Skeleton'
import { MONTHLY_NOTE, ageRangeLabel, leaveExplanation, memberCountText, monthlyFor } from '../lib/communityText'
import { friendlyError } from '@village/client/lib/errors'
import { useLoad } from '../lib/useLoad'

// /communities/:id: what a community is about, its member count (never its members), Join or Leave, and its posts.
export function CommunityDetailPage() {
  const { user } = useAuth()
  const { id = '' } = useParams()
  if (user && !canUseCommunities(user)) return <CommunitiesClosed pendingRoles={user.pendingRoles} />
  return <Detail key={id} id={id} />
}

function Detail({ id }: { id: string }) {
  const { data, error, loading, retry } = useLoad(id, () => communityApi.getCommunity(id))
  // The community as the member sees it after a join or leave; dropped again if the call fails.
  const [changed, setChanged] = useState<Community>()
  const [confirming, setConfirming] = useState(false)
  const [message, setMessage] = useState<{ kind: 'error' | 'success'; text: string }>()
  // A join or leave is being saved; the posts wait so they aren't asked for before the join lands.
  const [settling, setSettling] = useState(false)

  if (loading) return <main className="dashboard community-detail"><Skeleton label="Loading the community…" lines={4} /></main>
  if (error !== undefined || !data) return <main className="dashboard community-detail"><LoadFailed error={error} retry={retry} /></main>

  const c = changed ?? data

  async function change(next: Community, call: () => Promise<Community>, done: string, failed: string) {
    setConfirming(false)
    setMessage(undefined)
    const before = changed
    setChanged(next)
    setSettling(true)
    try {
      setChanged(await call())
      setMessage({ kind: 'success', text: done })
    } catch (err) {
      setChanged(before)
      setMessage({ kind: 'error', text: `${failed} ${friendlyError(err)}` })
    } finally {
      setSettling(false)
    }
  }

  const join = () => change(
    { ...c, isMember: true, myStatus: 'member', memberCount: c.memberCount + 1 },
    () => communityApi.joinCommunity(c.id), `You joined ${c.name}.`, `We couldn't join ${c.name}.`)
  const leave = () => change(
    { ...c, isMember: false, myStatus: c.kind === 'monthly' ? 'optedOut' : 'canJoin', memberCount: Math.max(c.memberCount - 1, 0) },
    () => communityApi.leaveCommunity(c.id), `You left ${c.name}.`, `We couldn't leave ${c.name}.`)

  return (
    <main className="dashboard community-detail">
      <p><Link to="/communities" className="back-link">← Communities</Link></p>

      <header className="community-detail-header">
        <p className="kind-label">{c.kind === 'monthly' ? 'Monthly community' : 'Topic community'}</p>
        <h1>{c.name}</h1>
        {c.description && <p className="community-description">{c.description}</p>}
        {c.kind === 'monthly' && c.ageLabel && <p className="muted">{monthlyFor(c)}</p>}
        {c.ageRanges.length > 0 && (
          <ul className="tags" aria-label="Age ranges">
            {c.ageRanges.map((key) => <li key={key}>{ageRangeLabel(key)}</li>)}
          </ul>
        )}
        <div className="community-detail-actions">
          <span className="member-count">{memberCountText(c.memberCount)}</span>
          {c.isMember && (
            <Link to={`/videos/upload?community=${encodeURIComponent(c.id)}`} className="btn btn-secondary">Upload a video</Link>
          )}
          {c.isMember ? (
            <button type="button" className="btn btn-secondary" onClick={() => setConfirming(true)}>Leave</button>
          ) : c.myStatus === 'notEligible' ? null : (
            <button type="button" className="btn btn-primary" onClick={join}>{c.myStatus === 'optedOut' ? 'Rejoin' : 'Join'}</button>
          )}
        </div>
        {c.kind === 'monthly' && <p className="monthly-note">{MONTHLY_NOTE}</p>}
        {message && <Alert kind={message.kind}>{message.text}</Alert>}
      </header>

      <PostFeed community={c} settling={settling} onJoin={join} />

      {confirming && (
        <ConfirmDialog title={`Leave ${c.name}?`} confirmLabel="Leave" busyLabel="Leaving…"
          onConfirm={leave} onCancel={() => setConfirming(false)}>
          <p>{leaveExplanation(c)}</p>
        </ConfirmDialog>
      )}
    </main>
  )
}

// Not found (unknown or archived) gets its own friendly message; anything else can be retried.
function LoadFailed({ error, retry }: { error: unknown; retry: () => void }) {
  if (error instanceof ApiError && error.status === 404)
    return (
      <div className="empty-state">
        <h1 className="section-title">This community isn't available</h1>
        <p>It may have been archived, or the link may be wrong. You can find other communities to join.</p>
        <Link to="/communities?tab=discover" className="btn btn-primary">Discover communities</Link>
      </div>
    )
  return (
    <div className="stack">
      <Alert kind="error">We couldn't load this community. {friendlyError(error)}</Alert>
      <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
      <p><Link to="/communities">Back to Communities</Link></p>
    </div>
  )
}
