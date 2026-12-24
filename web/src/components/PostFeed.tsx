import { useEffect, useRef, useState } from 'react'
import { authApi } from '../api/authApi'
import { postApi } from '../api/postApi'
import { ApiError, type Community, type Post } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { postError } from '@village/client/lib/postText'
import { useLoad } from '../lib/useLoad'
import { Alert } from './Alert'
import { Button } from './Button'
import { ConfirmDialog } from './ConfirmDialog'
import { PostCard, type PostAction } from './PostCard'
import { PostComposer } from './PostComposer'
import { ReportDialog } from './ReportDialog'
import { Skeleton } from './Skeleton'

interface Props {
  community: Community
  /** True while a join or leave is still being saved: the feed waits for it. */
  settling: boolean
  onJoin: () => void
}

type Message = { kind: 'error' | 'success'; text: string }

// The Posts section of a community page: members see the feed, everyone else is invited to join.
export function PostFeed({ community, settling, onJoin }: Props) {
  // Bumped to load the feed again from the top (after blocking someone).
  const [reloads, setReloads] = useState(0)
  const [message, setMessage] = useState<Message>()

  return (
    <section className="post-feed" aria-labelledby="posts-heading">
      <h2 id="posts-heading">Posts</h2>
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {settling ? <Skeleton label="Loading posts…" lines={3} />
        : community.isMember ? (
          <Feed key={`${community.id}#${reloads}`} communityId={community.id} onMessage={setMessage}
            onReload={() => setReloads((r) => r + 1)} onNotMember={onJoin} community={community} />
        ) : <JoinToSee community={community} onJoin={onJoin} />}
    </section>
  )
}

function JoinToSee({ community, onJoin }: { community: Community; onJoin: () => void }) {
  return (
    <div className="empty-state join-to-see">
      <h3>Join to see posts</h3>
      {community.myStatus === 'notEligible' ? (
        <p>Posts in {community.name} are for its members: parents of children of this age.</p>
      ) : (
        <>
          <p>Posts in {community.name} are only for its members. Join to read them and take part.</p>
          <button type="button" className="btn btn-primary" onClick={onJoin}>
            {community.myStatus === 'optedOut' ? 'Rejoin' : 'Join'} {community.name}
          </button>
        </>
      )}
    </div>
  )
}

interface FeedProps {
  communityId: string
  community: Community
  onMessage: (m: Message | undefined) => void
  onReload: () => void
  onNotMember: () => void
}

function Feed({ communityId, community, onMessage, onReload, onNotMember }: FeedProps) {
  const first = useLoad(communityId, () => postApi.postFeed(communityId))
  const [more, setMore] = useState<Post[]>([])
  const [cursor, setCursor] = useState<string | null>()
  const [loadingMore, setLoadingMore] = useState(false)
  const [moreError, setMoreError] = useState<string>()
  const [removed, setRemoved] = useState<string[]>([])
  const [acting, setActing] = useState<{ action: PostAction; post: Post }>()
  const [busy, setBusy] = useState(false)
  // A new object each time, so asking to focus the same post again still works.
  const [focus, setFocus] = useState<{ id?: string }>({})
  const focusId = focus.id
  const setFocusId = (id: string | undefined) => setFocus({ id })
  const [added, setAdded] = useState<Post[]>([]) // written here since the feed loaded, newest first
  const [updated, setUpdated] = useState<Record<string, Post>>({}) // edited here
  const [editingId, setEditingId] = useState<string>()
  const focusTarget = useRef<HTMLElement>(null)

  useEffect(() => { focusTarget.current?.focus() }, [focus])

  if (first.loading) return <Skeleton label="Loading posts…" lines={3} />
  if (first.error instanceof ApiError && first.error.title === 'NotAMember')
    return <JoinToSee community={{ ...community, isMember: false }} onJoin={onNotMember} />
  if (first.error !== undefined || !first.data)
    return (
      <div className="stack">
        <Alert kind="error">We couldn't load the posts. {postError(first.error)}</Alert>
        <Button type="button" variant="secondary" onClick={first.retry}>Try again</Button>
      </div>
    )

  const next = cursor === undefined ? first.data.nextCursor : cursor
  const seen = new Set<string>()
  const posts = [...added, ...first.data.items, ...more]
    .filter((p) => !removed.includes(p.id) && !seen.has(p.id) && seen.add(p.id))
    .map((p) => updated[p.id] ?? p)

  async function loadMore() {
    if (!next) return
    setLoadingMore(true)
    setMoreError(undefined)
    try {
      const page = await postApi.postFeed(communityId, next)
      setMore((m) => [...m, ...page.items])
      setCursor(page.nextCursor)
      setFocusId(page.items[0]?.id) // the first new post, so keyboard and screen reader users carry on reading
    } catch (err) {
      setMoreError(`We couldn't load more posts. ${postError(err)}`)
    } finally {
      setLoadingMore(false)
    }
  }

  async function act(run: () => Promise<void>, done: () => void, failed: string) {
    setBusy(true)
    onMessage(undefined)
    try {
      await run()
      setActing(undefined)
      done()
    } catch (err) {
      setActing(undefined)
      onMessage({ kind: 'error', text: `${failed} ${postError(err)}` })
    } finally {
      setBusy(false)
    }
  }

  const close = () => setActing(undefined)

  function onAction(action: PostAction, post: Post) {
    onMessage(undefined)
    if (action === 'edit') setEditingId(post.id)
    else setActing({ action, post })
  }

  function edited(post: Post) {
    setUpdated((u) => ({ ...u, [post.id]: post }))
    setEditingId(undefined)
    setFocusId(post.id)
    onMessage({ kind: 'success', text: post.isPending
      ? 'Your post was updated. It is waiting for a moderator to check it; until then, only you can see it.'
      : 'Your post was updated.' })
  }

  return (
    <>
      <WriteArea community={community} onPosted={(post) => setAdded((a) => [post, ...a])} />

      {posts.length === 0 ? (
        <div className="empty-state">
          <h3>No posts yet</h3>
          <p>Nothing has been posted in {community.name} yet.</p>
        </div>
      ) : (
        <ul className="post-list">
          {posts.map((p) => (
            <li key={p.id}>
              {p.id === editingId ? (
                <div className="post-card">
                  <PostComposer communityId={communityId} communityName={community.name} editing={p}
                    onSaved={edited} onCancel={() => { setEditingId(undefined); setFocusId(p.id) }} />
                </div>
              ) : (
                <PostCard post={p} ref={p.id === focusId ? focusTarget : undefined} onAction={onAction} />
              )}
            </li>
          ))}
        </ul>
      )}

      {next && (
        <div className="load-more">
          {moreError && <Alert kind="error">{moreError}</Alert>}
          <Button type="button" variant="secondary" busy={loadingMore} busyText="Loading…" onClick={loadMore}>
            Load more posts
          </Button>
        </div>
      )}

      {acting?.action === 'delete' && (
        <ConfirmDialog title="Delete this post?" confirmLabel="Delete" busyLabel="Deleting…" busy={busy} onCancel={close}
          onConfirm={() => act(() => postApi.deletePost(acting.post.id),
            () => { setRemoved((r) => [...r, acting.post.id]); onMessage({ kind: 'success', text: 'Your post was deleted.' }) },
            "We couldn't delete your post.")}>
          <p>It will disappear from {community.name} straight away. This can't be undone.</p>
        </ConfirmDialog>
      )}

      {acting?.action === 'report' && (
        <ReportDialog noun="post" busy={busy} onCancel={close}
          onReport={(reason, note) => act(() => postApi.reportPost(acting.post.id, reason, note),
            () => onMessage({ kind: 'success', text: 'Thank you for telling us. A moderator will look at this post.' }),
            "We couldn't send your report.")} />
      )}

      {acting?.action === 'block' && (
        <ConfirmDialog title={`Block ${acting.post.author.displayName}?`} confirmLabel="Block" busyLabel="Blocking…"
          busy={busy} onCancel={close}
          onConfirm={() => act(() => postApi.blockAuthor(acting.post.id),
            () => { onMessage({ kind: 'success', text: `You blocked ${acting.post.author.displayName}.` }); onReload() },
            `We couldn't block ${acting.post.author.displayName}.`)}>
          <p>You won't see each other's posts or comments anywhere in The Village.</p>
        </ConfirmDialog>
      )}
    </>
  )
}

// Above the feed: the composer, or why you can't post yet. Reading never needs any of this.
function WriteArea({ community, onPosted }: { community: Community; onPosted: (post: Post) => void }) {
  return (
    <WriteGate>
      <PostComposer communityId={community.id} communityName={community.name} onSaved={onPosted} />
    </WriteGate>
  )
}

/** Shows its children (a composer) only to people who can post; others are told why not. */
export function WriteGate({ children }: { children: React.ReactNode }) {
  const { user } = useAuth()
  if (!user) return null
  if (user.status === 'suspended')
    return <p className="notice">Your account is suspended, so you can't post or comment right now. You can still read.</p>
  if (user.mustVerifyEmail) return <VerifyEmailBanner />
  return children
}

function VerifyEmailBanner() {
  const [state, setState] = useState<'idle' | 'sending' | 'sent' | 'failed'>('idle')
  const [error, setError] = useState('')

  async function resend() {
    setState('sending')
    try {
      await authApi.resendVerification()
      setState('sent')
    } catch (err) {
      setError(postError(err))
      setState('failed')
    }
  }

  return (
    <div className="notice verify-banner">
      <p><strong>Verify your email address to post.</strong> You can still read everything here.
        Use the link we emailed you, or ask for a new one.</p>
      {state === 'sent'
        ? <p role="status">We've sent a new link. Check your inbox.</p>
        : (
          <button type="button" className="link-button" onClick={resend} disabled={state === 'sending'}
            aria-busy={state === 'sending' || undefined}>
            {state === 'sending' ? 'Sending…' : 'Send me a new link'}
          </button>
        )}
      {state === 'failed' && <Alert kind="error">We couldn't send a new link. {error}</Alert>}
    </div>
  )
}
