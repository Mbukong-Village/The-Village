import { useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { communityApi } from '../api/communityApi'
import { moderationApi } from '../api/moderationApi'
import type { Community, Post } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { AdminPeople } from '../components/AdminPeople'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { Skeleton } from '../components/Skeleton'
import { POST_MAX, cleanText } from '@village/client/lib/postRules'
import { counterText, postError, postPath } from '@village/client/lib/postText'
import { isAdmin } from '../lib/staff'
import { useLoad } from '../lib/useLoad'
import { StaffOnly } from './ModerationPage'

// Admin tools: find people (suspend, send a reset link) and publish a post as the Community Team.
export function AdminPage() {
  const { user } = useAuth()
  if (user && !isAdmin(user)) return <StaffOnly title="Admin" text="This page is for Admins." />
  return (
    <main className="dashboard">
      <header className="dashboard-header"><h1>Admin</h1></header>
      <AdminPeople />
      <TeamPostForm />
    </main>
  )
}

// Every community the Admin can see, all pages.
async function allCommunities(): Promise<Community[]> {
  const items: Community[] = []
  for (let page = 1; page <= 20; page++) {
    const r = await communityApi.browseCommunities({ page, pageSize: 50 })
    items.push(...r.items)
    if (items.length >= r.total || r.items.length === 0) break
  }
  return items
}

function TeamPostForm() {
  const communities = useLoad('communities', allCommunities)
  const [communityId, setCommunityId] = useState('')
  const [body, setBody] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const [published, setPublished] = useState<{ post: Post; communityName: string }>()
  const length = cleanText(body).length

  async function submit(e: FormEvent) {
    e.preventDefault()
    setPublished(undefined)
    if (!communityId) return setError('Choose a community first.')
    if (length === 0) return setError('Write something first.')
    if (length > POST_MAX) return setError("That's too long. Shorten it and try again.")
    setBusy(true)
    setError(undefined)
    try {
      const post = await moderationApi.publishTeamPost(communityId, body)
      const communityName = communities.data?.find((c) => c.id === communityId)?.name ?? 'the community'
      setPublished({ post, communityName })
      setBody('')
    } catch (err) {
      setError(`We couldn't publish it. ${postError(err)}`)
    } finally {
      setBusy(false)
    }
  }

  return (
    <section className="panel" aria-labelledby="team-post-heading">
      <h2 id="team-post-heading">Post as Community Team</h2>
      <p className="muted">
        Published at once, without review, as "Community Team" with a Team badge. Members never see which Admin
        wrote it; the audit log records it.
      </p>
      {communities.loading ? <Skeleton label="Loading communities…" lines={2} />
        : communities.error ? (
          <>
            <Alert kind="error">We couldn't load the communities. {postError(communities.error)}</Alert>
            <Button type="button" variant="secondary" onClick={communities.retry}>Try again</Button>
          </>
        ) : (
          <form onSubmit={(e) => void submit(e)} noValidate>
            {error && <Alert kind="error">{error}</Alert>}
            {published && (
              <Alert kind="success">
                Published in {published.communityName}. <Link to={postPath(published.post)}>View the post</Link>
              </Alert>
            )}
            <div className="field">
              <label htmlFor="team-community">Community</label>
              <select id="team-community" value={communityId} onChange={(e) => setCommunityId(e.target.value)} disabled={busy}>
                <option value="">Choose a community</option>
                {communities.data!.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
              </select>
            </div>
            <div className="field">
              <label htmlFor="team-body">Post</label>
              <textarea id="team-body" rows={6} value={body} aria-describedby="team-body-count"
                onChange={(e) => setBody(e.target.value)} disabled={busy} />
              <p id="team-body-count" className="muted">{counterText(length, POST_MAX)}</p>
            </div>
            <Button busy={busy} busyText="Publishing…">Publish as Community Team</Button>
          </form>
        )}
    </section>
  )
}
