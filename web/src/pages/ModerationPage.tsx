import { useState } from 'react'
import { Link } from 'react-router'
import { moderationApi } from '../api/moderationApi'
import { ApiError, type CommentReviewItem, type ReviewItem } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { PostImages } from '../components/PostImages'
import { Skeleton } from '../components/Skeleton'
import { counterText, postError, timeAgo } from '@village/client/lib/postText'
import { REJECT_REASON_MAX, canReview } from '../lib/staff'
import { useLoad } from '../lib/useLoad'

type Message = { kind: 'error' | 'success'; text: string }

// The review queues (Moderators and Admins): posts, then comments, waiting until someone approves
// them (published) or rejects them (only the writer sees them, with the reason). Oldest first. Posts and
// comments with pictures always wait here; the pictures are shown so they can be checked.
export function ModerationPage() {
  const { user } = useAuth()
  if (user && !canReview(user))
    return <StaffOnly title="Review posts" text="This page is for Moderators and Admins." />
  return <Queues />
}

export function StaffOnly({ title, text }: { title: string; text: string }) {
  return (
    <main className="dashboard">
      <header className="dashboard-header"><h1>{title}</h1></header>
      <section className="panel"><p>{text}</p></section>
    </main>
  )
}

function Queues() {
  const [message, setMessage] = useState<Message>()
  return (
    <main className="dashboard">
      <header className="dashboard-header">
        <h1>Review posts</h1>
        <p className="muted">Approve a post or comment to publish it. Rejected ones are seen only by their writer, with your reason.
          Check every picture: no child's name, school or location, and nothing unsafe.</p>
      </header>
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      <ReviewSection<ReviewItem> noun="post" heading="Posts" emptyText="Nothing is waiting for review." onMessage={setMessage}
        load={(cursor) => moderationApi.reviewQueue(cursor)}
        approve={(item) => moderationApi.approvePost(item.id, item.submittedAt)}
        reject={(item, reason) => moderationApi.rejectPost(item.id, item.submittedAt, reason)} />
      <ReviewSection<CommentReviewItem> noun="comment" heading="Comments" emptyText="No comments are waiting for review."
        onMessage={setMessage}
        load={(cursor) => moderationApi.commentReviewQueue(cursor)}
        approve={(item) => moderationApi.approveComment(item.id, item.submittedAt)}
        reject={(item, reason) => moderationApi.rejectComment(item.id, item.submittedAt, reason)} />
    </main>
  )
}

type Item = ReviewItem | CommentReviewItem

function ReviewSection<T extends Item>({ noun, heading, emptyText, load, approve, reject, onMessage }: {
  noun: 'post' | 'comment'
  heading: string
  emptyText: string
  load: (cursor?: string | null) => Promise<{ items: T[]; nextCursor: string | null }>
  approve: (item: T) => Promise<unknown>
  reject: (item: T, reason?: string) => Promise<unknown>
  onMessage: (message: Message | undefined) => void
}) {
  const [reload, setReload] = useState(0)
  const first = useLoad(`${noun}-queue#${reload}`, () => load())
  const [more, setMore] = useState<{ items: T[]; next: string | null }>()
  const [loadingMore, setLoadingMore] = useState(false)
  const [decided, setDecided] = useState<ReadonlySet<string>>(new Set())
  const [busyId, setBusyId] = useState<string>()
  const [rejecting, setRejecting] = useState<T>()
  const [reason, setReason] = useState('')
  const headingId = `review-${noun}s`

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
      const page = await load(next)
      setMore((m) => ({ items: [...(m?.items ?? []), ...page.items], next: page.nextCursor }))
    } catch (err) {
      onMessage({ kind: 'error', text: `We couldn't load more ${noun}s. ${postError(err)}` })
    } finally {
      setLoadingMore(false)
    }
  }

  async function decide(item: T, approved: boolean) {
    setBusyId(item.id)
    onMessage(undefined)
    try {
      if (approved) await approve(item)
      else await reject(item, reason.trim() || undefined)
      setDecided((d) => new Set(d).add(item.id))
      onMessage({ kind: 'success', text: approved
        ? `Approved. ${item.author.displayName}'s ${noun} is now published in ${item.communityName}.`
        : `Rejected. Only ${item.author.displayName} can see the ${noun} now${reason.trim() ? ', with your reason' : ''}.` })
      setRejecting(undefined)
      setReason('')
    } catch (err) {
      setRejecting(undefined)
      onMessage({ kind: 'error', text: `We couldn't ${approved ? 'approve' : 'reject'} it. ${postError(err)}` })
      // Someone else decided, or the writer edited it: show the queue as it is now.
      if (err instanceof ApiError && ['NotAwaitingReview', 'ChangedDuringReview', 'PostNotFound', 'CommentNotFound'].includes(err.title)) startOver()
    } finally {
      setBusyId(undefined)
    }
  }

  return (
    <section className="review-section" aria-labelledby={headingId}>
      <h2 id={headingId}>{heading}</h2>
      {first.loading ? <Skeleton label={`Loading ${noun}s to review…`} cards={2} />
        : first.error ? (
          <div className="panel">
            <Alert kind="error">We couldn't load the {noun}s to review. {postError(first.error)}</Alert>
            <Button type="button" variant="secondary" onClick={first.retry}>Try again</Button>
          </div>
        ) : items.length === 0 ? (
          <div className="panel">
            <p>{emptyText}</p>
            <Button type="button" variant="secondary" onClick={startOver}
              label={noun === 'post' ? undefined : 'Check comments again'}>Check again</Button>
          </div>
        ) : (
          <ul className="review-list" aria-label={`${heading} waiting for review`}>
            {items.map((item) => {
              const owner = `${item.author.displayName}'s ${noun}`
              return (
                <li key={item.id}>
                  <article className="post-card" aria-labelledby={`review-${item.id}`}>
                    <header className="post-meta">
                      <h3 id={`review-${item.id}`} className="post-author">
                        {item.author.displayName}<span className="visually-hidden">'s {noun}</span>
                      </h3>
                      <span className="muted">
                        in <Link to={`/communities/${item.communityId}`}>{item.communityName}</Link> ·{' '}
                        <time dateTime={item.submittedAt} title={new Date(item.submittedAt).toLocaleString()}>
                          {timeAgo(item.submittedAt)}
                        </time>
                        {item.editedAt && <> · Edited</>}
                      </span>
                      {item.flaggedByScreening && <span className="post-pending">Flagged by screening</span>}
                      {item.images.length > 0 && <span className="post-pending">{item.images.length === 1 ? '1 picture' : `${item.images.length} pictures`}</span>}
                    </header>
                    {'postBody' in item && <p className="muted review-context">On the post: {item.postBody || '(pictures only)'}</p>}
                    {item.body && <p className="post-body">{item.body}</p>}
                    <PostImages images={item.images} owner={owner} />
                    <footer className="review-actions">
                      <Button type="button" busy={busyId === item.id} busyText="Saving…" onClick={() => void decide(item, true)}
                        label={busyId === item.id ? undefined : `Approve ${owner}`}>
                        Approve
                      </Button>
                      <Button type="button" variant="secondary" onClick={() => { onMessage(undefined); setRejecting(item) }}
                        label={`Reject ${owner}`}>
                        Reject
                      </Button>
                    </footer>
                  </article>
                </li>
              )
            })}
          </ul>
        )}
      {!first.loading && !first.error && next && (
        <div className="load-more">
          <Button type="button" variant="secondary" busy={loadingMore} busyText="Loading…" onClick={() => void loadMore()}
            label={`Load more ${noun}s`}>Load more</Button>
        </div>
      )}

      {rejecting && (
        <ConfirmDialog title={`Reject ${rejecting.author.displayName}'s ${noun}?`} confirmLabel="Reject" busyLabel="Rejecting…"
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
    </section>
  )
}
