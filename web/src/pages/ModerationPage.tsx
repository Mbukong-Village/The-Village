import { useState } from 'react'
import { Link } from 'react-router'
import { moderationApi } from '../api/moderationApi'
import { ApiError, type ReviewItem } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { Skeleton } from '../components/Skeleton'
import { counterText, postError, timeAgo } from '@village/client/lib/postText'
import { REJECT_REASON_MAX, canReview } from '../lib/staff'
import { useLoad } from '../lib/useLoad'

type Message = { kind: 'error' | 'success'; text: string }

// The review queue (Moderators and Admins): every post waits here until someone approves it
// (published) or rejects it (only its writer sees it, with the reason). Oldest first.
export function ModerationPage() {
  const { user } = useAuth()
  if (user && !canReview(user))
    return <StaffOnly title="Review posts" text="This page is for Moderators and Admins." />
  return <Queue />
}

export function StaffOnly({ title, text }: { title: string; text: string }) {
  return (
    <main className="dashboard">
      <header className="dashboard-header"><h1>{title}</h1></header>
      <section className="panel"><p>{text}</p></section>
    </main>
  )
}

function Queue() {
  const [reload, setReload] = useState(0)
  const first = useLoad(`queue#${reload}`, () => moderationApi.reviewQueue())
  const [more, setMore] = useState<{ items: ReviewItem[]; next: string | null }>()
  const [loadingMore, setLoadingMore] = useState(false)
  const [decided, setDecided] = useState<ReadonlySet<string>>(new Set())
  const [busyId, setBusyId] = useState<string>()
  const [rejecting, setRejecting] = useState<ReviewItem>()
  const [reason, setReason] = useState('')
  const [message, setMessage] = useState<Message>()

  const items = [...(first.data?.items ?? []), ...(more?.items ?? [])].filter((i) => !decided.has(i.id))
  const next = more ? more.next : first.data?.nextCursor ?? null

  function startOver() {
    setMore(undefined)
    setDecided(new Set())
    setReload((r) => r + 1)
  }

  async function loadMore() {
    if (!next) return
    setLoadingMore(true)
    try {
      const page = await moderationApi.reviewQueue(next)
      setMore((m) => ({ items: [...(m?.items ?? []), ...page.items], next: page.nextCursor }))
    } catch (err) {
      setMessage({ kind: 'error', text: `We couldn't load more posts. ${postError(err)}` })
    } finally {
      setLoadingMore(false)
    }
  }

  async function decide(item: ReviewItem, approve: boolean) {
    setBusyId(item.id)
    setMessage(undefined)
    try {
      if (approve) await moderationApi.approvePost(item.id, item.submittedAt)
      else await moderationApi.rejectPost(item.id, item.submittedAt, reason.trim() || undefined)
      setDecided((d) => new Set(d).add(item.id))
      setMessage({ kind: 'success', text: approve
        ? `Approved. ${item.author.displayName}'s post is now published in ${item.communityName}.`
        : `Rejected. Only ${item.author.displayName} can see the post now${reason.trim() ? ', with your reason' : ''}.` })
      setRejecting(undefined)
      setReason('')
    } catch (err) {
      setRejecting(undefined)
      setMessage({ kind: 'error', text: `We couldn't ${approve ? 'approve' : 'reject'} it. ${postError(err)}` })
      // Someone else decided, or the writer edited it: show the queue as it is now.
      if (err instanceof ApiError && ['NotAwaitingReview', 'ChangedDuringReview', 'PostNotFound'].includes(err.title)) startOver()
    } finally {
      setBusyId(undefined)
    }
  }

  return (
    <main className="dashboard">
      <header className="dashboard-header">
        <h1>Review posts</h1>
        <p className="muted">Approve a post to publish it. Rejected posts are seen only by their writer, with your reason.</p>
      </header>
      {message && <Alert kind={message.kind}>{message.text}</Alert>}

      {first.loading ? <Skeleton label="Loading posts to review…" cards={3} />
        : first.error ? (
          <section className="panel">
            <Alert kind="error">We couldn't load the posts to review. {postError(first.error)}</Alert>
            <Button type="button" variant="secondary" onClick={first.retry}>Try again</Button>
          </section>
        ) : items.length === 0 ? (
          <section className="panel">
            <p>Nothing is waiting for review.</p>
            <Button type="button" variant="secondary" onClick={startOver}>Check again</Button>
          </section>
        ) : (
          <ul className="review-list" aria-label="Posts waiting for review">
            {items.map((item) => (
              <li key={item.id}>
                <article className="post-card" aria-labelledby={`review-${item.id}`}>
                  <header className="post-meta">
                    <h2 id={`review-${item.id}`} className="post-author">
                      {item.author.displayName}<span className="visually-hidden">'s post</span>
                    </h2>
                    <span className="muted">
                      in <Link to={`/communities/${item.communityId}`}>{item.communityName}</Link> ·{' '}
                      <time dateTime={item.submittedAt} title={new Date(item.submittedAt).toLocaleString()}>
                        {timeAgo(item.submittedAt)}
                      </time>
                      {item.editedAt && <> · Edited</>}
                    </span>
                    {item.flaggedByScreening && <span className="post-pending">Flagged by screening</span>}
                  </header>
                  <p className="post-body">{item.body}</p>
                  <footer className="review-actions">
                    <Button type="button" busy={busyId === item.id} busyText="Saving…" onClick={() => void decide(item, true)}
                      label={busyId === item.id ? undefined : `Approve ${item.author.displayName}'s post`}>
                      Approve
                    </Button>
                    <Button type="button" variant="secondary" onClick={() => { setMessage(undefined); setRejecting(item) }}
                      label={`Reject ${item.author.displayName}'s post`}>
                      Reject
                    </Button>
                  </footer>
                </article>
              </li>
            ))}
          </ul>
        )}
      {!first.loading && !first.error && next && (
        <div className="load-more">
          <Button type="button" variant="secondary" busy={loadingMore} busyText="Loading…" onClick={() => void loadMore()}>Load more</Button>
        </div>
      )}

      {rejecting && (
        <ConfirmDialog title={`Reject ${rejecting.author.displayName}'s post?`} confirmLabel="Reject" busyLabel="Rejecting…"
          busy={busyId === rejecting.id} confirmDisabled={reason.trim().length > REJECT_REASON_MAX}
          onCancel={() => { setRejecting(undefined); setReason('') }} onConfirm={() => void decide(rejecting, false)}>
          <p>It won't be published. Only the writer will see it, marked "Not approved". They can edit it to send it again.</p>
          <div className="field">
            <label htmlFor="reject-reason">Reason for the writer (optional)</label>
            <textarea id="reject-reason" rows={3} value={reason} aria-describedby="reject-reason-count"
              onChange={(e) => setReason(e.target.value)} disabled={busyId === rejecting.id} />
            <p id="reject-reason-count" className="muted">{counterText(reason.trim().length, REJECT_REASON_MAX)}</p>
          </div>
        </ConfirmDialog>
      )}
    </main>
  )
}
