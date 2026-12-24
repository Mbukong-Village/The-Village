import { useEffect, useId, useRef, useState } from 'react'
import { Link, Navigate, useParams } from 'react-router'
import { communityApi } from '../api/communityApi'
import { postApi } from '../api/postApi'
import { ApiError, type Comment, type Community, type Post } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { ActionsMenu, type ContentAction } from '../components/ActionsMenu'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { CommunitiesClosed } from '../components/CommunitiesClosed'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LikeButton } from '../components/LikeButton'
import { CommentComposer, PostComposer } from '../components/PostComposer'
import { WriteGate } from '../components/PostFeed'
import { ReportDialog } from '../components/ReportDialog'
import { Skeleton } from '../components/Skeleton'
import { canUseCommunities } from '../lib/communityAccess'
import { friendlyError } from '@village/client/lib/errors'
import { PostImages } from '../components/PostImages'
import { PostLabels, PostStatusNote } from '../components/PostStatus'
import { actionsFor, commentCountText, isPublished, postError, postPath, timeAgo } from '@village/client/lib/postText'
import { useLoad } from '../lib/useLoad'

type Message = { kind: 'error' | 'success'; text: string }
const SHARE_NOTE_MS = 4000

// /communities/:id/posts/:postId: one post, its comments and a comment box. Members only: a shared
// link opened by someone else offers Join (the API tells us which community, and nothing about the post).
export function PostDetailPage() {
  const { user } = useAuth()
  const { id = '', postId = '' } = useParams()
  if (user && !canUseCommunities(user)) return <CommunitiesClosed pendingRoles={user.pendingRoles} />
  return <Detail key={postId} communityId={id} postId={postId} />
}

function Detail({ communityId, postId }: { communityId: string; postId: string }) {
  // Bumped to load everything again (after joining, or after blocking someone).
  const [reloads, setReloads] = useState(0)
  const [message, setMessage] = useState<Message>()
  const [gone, setGone] = useState<string>() // set after deleting the post or blocking its writer
  const post = useLoad(`${postId}#${reloads}`, () => postApi.getPost(postId))
  const community = useLoad(`${communityId}#${reloads}`, () => communityApi.getCommunity(communityId))
  const name = community.data?.name
  const backTo = `/communities/${encodeURIComponent(communityId)}`
  const back = <p><Link to={backTo} className="back-link">← {name ?? 'Community'}</Link></p>
  const reload = () => setReloads((r) => r + 1)

  let body
  if (gone) {
    body = (
      <div className="empty-state">
        <h1 className="section-title">{gone}</h1>
        <Link to={backTo} className="btn btn-primary">Back to {name ?? 'the community'}</Link>
      </div>
    )
  } else if (post.loading) {
    body = <Skeleton label="Loading the post…" lines={4} />
  } else if (post.error instanceof ApiError && post.error.title === 'NotAMember') {
    const id = typeof post.error.extras.communityId === 'string' ? post.error.extras.communityId : communityId
    body = <JoinToView communityId={id} onJoined={reload} />
  } else if (post.error instanceof ApiError && post.error.status === 404) {
    body = (
      <div className="empty-state">
        <h1 className="section-title">This post isn't available</h1>
        <p>It may have been deleted, or the link may be wrong.</p>
        <Link to={backTo} className="btn btn-primary">Back to {name ?? 'the community'}</Link>
      </div>
    )
  } else if (post.error !== undefined || !post.data) {
    body = (
      <div className="stack">
        <Alert kind="error">We couldn't load this post. {postError(post.error)}</Alert>
        <Button type="button" variant="secondary" onClick={post.retry}>Try again</Button>
      </div>
    )
  } else if (post.data.communityId !== communityId) {
    return <Navigate to={postPath(post.data)} replace /> // the right address for this post
  } else {
    body = (
      <Loaded key={reloads} initial={post.data} communityName={name ?? 'this community'} onMessage={setMessage}
        onGone={setGone} onBlocked={(text) => { setMessage({ kind: 'success', text }); reload() }} />
    )
  }

  return (
    <main className="dashboard community-detail post-detail">
      {back}
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {body}
    </main>
  )
}

// Someone who isn't a member opened a link to a post: say which community it's in and offer Join.
function JoinToView({ communityId, onJoined }: { communityId: string; onJoined: () => void }) {
  const community = useLoad(communityId, () => communityApi.getCommunity(communityId))
  const [joining, setJoining] = useState(false)
  const [error, setError] = useState<string>()
  const c: Community | undefined = community.data
  const name = c?.name ?? 'this community'

  async function join() {
    setJoining(true)
    setError(undefined)
    try {
      await communityApi.joinCommunity(communityId)
      onJoined()
    } catch (err) {
      setError(`We couldn't join ${name}. ${friendlyError(err)}`)
      setJoining(false)
    }
  }

  if (community.loading) return <Skeleton label="Loading…" lines={2} />
  return (
    <div className="empty-state join-to-see">
      <h1 className="section-title">Join this community to view this post</h1>
      {c?.myStatus === 'notEligible' ? (
        <p>This post is in {name}, which is for parents of children of another age.</p>
      ) : (
        <>
          <p>This post is in {name}. Only members can read it and take part.</p>
          <Button type="button" busy={joining} busyText="Joining…" onClick={join}>
            {c?.myStatus === 'optedOut' ? 'Rejoin' : 'Join'} {c?.name ?? 'the community'}
          </Button>
        </>
      )}
      {error && <Alert kind="error">{error}</Alert>}
    </div>
  )
}

interface LoadedProps {
  initial: Post
  communityName: string
  onMessage: (m: Message | undefined) => void
  onGone: (text: string) => void
  onBlocked: (text: string) => void
}

// The post and its comments. The post's counts change here as comments come and go.
function Loaded({ initial, communityName, onMessage, onGone, onBlocked }: LoadedProps) {
  const [post, setPost] = useState(initial)
  return (
    <>
      <PostView post={post} setPost={setPost} communityName={communityName} onMessage={onMessage} onGone={onGone} />
      <Comments post={post} communityName={communityName} onBlocked={onBlocked}
        onCount={(delta) => setPost((p) => ({ ...p, commentCount: Math.max(p.commentCount + delta, 0) }))} />
    </>
  )
}

/*
 * Updates a like at once and puts it back, with a message, if the call fails. One call at a time per
 * item: a second tap while the first is on its way is ignored.
 */
function useLikes() {
  const busy = useRef(new Set<string>())
  return async function toggle<T extends { id: string; isLiked: boolean; likeCount: number }>(
    item: T, apply: (next: T) => void, call: (liked: boolean) => Promise<{ likeCount: number; isLiked: boolean }>,
    failed: (err: unknown, liked: boolean) => void,
  ) {
    if (busy.current.has(item.id)) return
    busy.current.add(item.id)
    const liked = !item.isLiked
    apply({ ...item, isLiked: liked, likeCount: Math.max(item.likeCount + (liked ? 1 : -1), 0) })
    try {
      const result = await call(liked)
      apply({ ...item, isLiked: result.isLiked, likeCount: result.likeCount })
    } catch (err) {
      apply(item)
      failed(err, liked)
    } finally {
      busy.current.delete(item.id)
    }
  }
}

function PostView({ post, setPost, communityName, onMessage, onGone }: {
  post: Post
  setPost: React.Dispatch<React.SetStateAction<Post>>
  communityName: string
  onMessage: (m: Message | undefined) => void
  onGone: (text: string) => void
}) {
  const [editing, setEditing] = useState(false)
  const [acting, setActing] = useState<ContentAction>()
  const [busy, setBusy] = useState(false)
  const [likeError, setLikeError] = useState<string>()
  const toggle = useLikes()
  const name = post.author.displayName

  async function act(run: () => Promise<void>, done: () => void, failed: string) {
    setBusy(true)
    onMessage(undefined)
    try {
      await run()
      done()
    } catch (err) {
      onMessage({ kind: 'error', text: `${failed} ${postError(err)}` })
    } finally {
      setActing(undefined)
      setBusy(false)
    }
  }

  const like = () => {
    setLikeError(undefined)
    const apply = (n: Post) => setPost((p) => ({ ...p, isLiked: n.isLiked, likeCount: n.likeCount }))
    void toggle(post, apply, (liked) => (liked ? postApi.likePost(post.id) : postApi.unlikePost(post.id)),
      (err, liked) => setLikeError(`We couldn't ${liked ? 'like' : 'unlike'} this post. ${postError(err)}`))
  }

  return (
    <article className="post-card post-full" aria-labelledby="post-heading">
      <header className="post-meta">
        <h1 id="post-heading" className="post-author">
          {name}<span className="visually-hidden">'s post in {communityName}</span>
        </h1>
        <span className="muted">
          <time dateTime={post.createdAt} title={new Date(post.createdAt).toLocaleString()}>{timeAgo(post.createdAt)}</time>
          {post.editedAt && <> · Edited</>}
        </span>
        <PostLabels post={post} />
        <ActionsMenu label={`More actions for ${name}'s post`} items={actionsFor(post.isMine, 'post', name, !post.isTeam && !post.isFormerMember)}
          onSelect={(a) => { onMessage(undefined); if (a === 'edit') setEditing(true); else setActing(a) }} />
      </header>

      {editing ? (
        <PostComposer communityId={post.communityId} communityName={communityName} editing={post}
          onCancel={() => setEditing(false)}
          onSaved={(p) => {
            setPost(p)
            setEditing(false)
            onMessage({ kind: 'success', text: p.isPending
              ? 'Your post was updated. It is waiting for a moderator to check it; until then, only you can see it.'
              : 'Your post was updated.' })
          }} />
      ) : (
        post.body && <p className="post-body post-body-full">{post.body}</p>
      )}
      <PostImages images={post.images} owner={`${name}'s post`} />
      <PostStatusNote post={post} />

      <footer className="post-actions">
        {isPublished(post) && <LikeButton liked={post.isLiked} count={post.likeCount} what={`${name}'s post`} onToggle={like} />}
        <span className="muted">{commentCountText(post.commentCount)}</span>
        <ShareButton path={postPath(post)} />
      </footer>
      {likeError && <Alert kind="error">{likeError}</Alert>}

      {acting === 'delete' && (
        <ConfirmDialog title="Delete this post?" confirmLabel="Delete" busyLabel="Deleting…" busy={busy}
          onCancel={() => setActing(undefined)}
          onConfirm={() => act(() => postApi.deletePost(post.id), () => onGone('Your post was deleted'), "We couldn't delete your post.")}>
          <p>It will disappear from {communityName} straight away, with its comments. This can't be undone.</p>
        </ConfirmDialog>
      )}
      {acting === 'report' && (
        <ReportDialog noun="post" busy={busy} onCancel={() => setActing(undefined)}
          onReport={(reason, note) => act(() => postApi.reportPost(post.id, reason, note),
            () => onMessage({ kind: 'success', text: 'Thank you for telling us. A moderator will look at this post.' }),
            "We couldn't send your report.")} />
      )}
      {acting === 'block' && (
        <ConfirmDialog title={`Block ${name}?`} confirmLabel="Block" busyLabel="Blocking…" busy={busy}
          onCancel={() => setActing(undefined)}
          onConfirm={() => act(() => postApi.blockAuthor(post.id), () => onGone(`You blocked ${name}`),
            `We couldn't block ${name}.`)}>
          <p>You won't see each other's posts or comments anywhere in The Village.</p>
        </ConfirmDialog>
      )}
    </article>
  )
}

// Copies the post's address. Only members can open it; anyone else is offered Join.
function ShareButton({ path }: { path: string }) {
  const [state, setState] = useState<'idle' | 'copied' | 'failed'>('idle')
  const url = `${window.location.origin}${path}`

  useEffect(() => {
    if (state !== 'copied') return
    const timer = setTimeout(() => setState('idle'), SHARE_NOTE_MS)
    return () => clearTimeout(timer)
  }, [state])

  async function share() {
    try {
      await navigator.clipboard.writeText(url)
      setState('copied')
    } catch {
      setState('failed')
    }
  }

  return (
    <span className="share">
      <button type="button" className="btn btn-secondary btn-small" onClick={share}>Share</button>
      <span role="status" className="muted">{state === 'copied' ? 'Link copied' : ''}</span>
      {state === 'failed' && (
        <label className="share-fallback">
          We couldn't copy the link. Copy it from here:
          <input readOnly value={url} onFocus={(e) => e.currentTarget.select()} />
        </label>
      )}
    </span>
  )
}

function Comments({ post, communityName, onCount, onBlocked }: {
  post: Post
  communityName: string
  onCount: (delta: number) => void
  onBlocked: (text: string) => void
}) {
  const first = useLoad(post.id, () => postApi.comments(post.id))
  const [more, setMore] = useState<Comment[]>([])
  const [cursor, setCursor] = useState<string | null>()
  const [loadingMore, setLoadingMore] = useState(false)
  const [added, setAdded] = useState<Comment[]>([])
  const [updated, setUpdated] = useState<Record<string, Comment>>({})
  const [removed, setRemoved] = useState<string[]>([])
  const [editingId, setEditingId] = useState<string>()
  const [acting, setActing] = useState<{ action: ContentAction; comment: Comment }>()
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<Message>()
  const [focus, setFocus] = useState<{ id?: string }>({})
  const focusTarget = useRef<HTMLElement>(null)
  const toggle = useLikes()

  useEffect(() => { focusTarget.current?.focus() }, [focus])

  let list
  const next = cursor === undefined ? first.data?.nextCursor : cursor
  const seen = new Set<string>()
  const comments = first.data ? [...first.data.items, ...more, ...added]
    .filter((c) => !removed.includes(c.id) && !seen.has(c.id) && seen.add(c.id))
    .map((c) => updated[c.id] ?? c) : []
  const update = (c: Comment) => setUpdated((u) => ({ ...u, [c.id]: c }))

  async function loadMore() {
    if (!next) return
    setLoadingMore(true)
    setMessage(undefined)
    try {
      const page = await postApi.comments(post.id, next)
      setMore((m) => [...m, ...page.items])
      setCursor(page.nextCursor)
      setFocus({ id: page.items[0]?.id })
    } catch (err) {
      setMessage({ kind: 'error', text: `We couldn't load more comments. ${postError(err)}` })
    } finally {
      setLoadingMore(false)
    }
  }

  async function act(run: () => Promise<void>, done: () => void, failed: string) {
    setBusy(true)
    setMessage(undefined)
    try {
      await run()
      done()
    } catch (err) {
      setMessage({ kind: 'error', text: `${failed} ${postError(err)}` })
    } finally {
      setActing(undefined)
      setBusy(false)
    }
  }

  const like = (c: Comment) => {
    setMessage(undefined)
    void toggle(c, update, (liked) => (liked ? postApi.likeComment(c.id) : postApi.unlikeComment(c.id)),
      (err, liked) => setMessage({ kind: 'error', text: `We couldn't ${liked ? 'like' : 'unlike'} that comment. ${postError(err)}` }))
  }

  if (first.loading) list = <Skeleton label="Loading comments…" lines={3} />
  else if (first.error !== undefined)
    list = (
      <div className="stack">
        <Alert kind="error">We couldn't load the comments. {postError(first.error)}</Alert>
        <Button type="button" variant="secondary" onClick={first.retry}>Try again</Button>
      </div>
    )
  else if (comments.length === 0) list = <p className="muted">No comments yet.</p>
  else
    list = (
      <ul className="comment-list">
        {comments.map((c) => (
          <li key={c.id}>
            {c.id === editingId ? (
              <div className="comment">
                <CommentComposer postId={post.id} communityName={communityName} editing={c}
                  onCancel={() => { setEditingId(undefined); setFocus({ id: c.id }) }}
                  onSaved={(saved) => {
                    if (!c.isPending && saved.isPending) onCount(-1)
                    update(saved)
                    setEditingId(undefined)
                    setFocus({ id: c.id })
                    setMessage({ kind: 'success', text: saved.isPending
                      ? 'Your comment was updated. It is waiting for a moderator to check it; until then, only you can see it.'
                      : 'Your comment was updated.' })
                  }} />
              </div>
            ) : (
              <CommentItem comment={c} ref={c.id === focus.id ? focusTarget : undefined} onLike={() => like(c)}
                onAction={(action) => { setMessage(undefined); if (action === 'edit') setEditingId(c.id); else setActing({ action, comment: c }) }} />
            )}
          </li>
        ))}
      </ul>
    )

  const closed = post.isLocked ? "This post is locked, so it can't take new comments."
    : post.isPending ? 'Comments open once a moderator has checked this post.'
    : post.isRejected ? 'Comments open once a moderator approves this post.' : undefined

  return (
    <section className="comments" aria-labelledby="comments-heading">
      <h2 id="comments-heading">Comments</h2>
      {list}
      {next && !first.loading && (
        <div className="load-more">
          <Button type="button" variant="secondary" busy={loadingMore} busyText="Loading…" onClick={loadMore}>
            Load more comments
          </Button>
        </div>
      )}
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {closed ? <p className="notice">{closed}</p> : (
        <WriteGate>
          <CommentComposer postId={post.id} communityName={communityName}
            onSaved={(c) => { setAdded((a) => [...a, c]); if (!c.isPending) onCount(+1) }} />
        </WriteGate>
      )}

      {acting?.action === 'delete' && (
        <ConfirmDialog title="Delete this comment?" confirmLabel="Delete" busyLabel="Deleting…" busy={busy}
          onCancel={() => setActing(undefined)}
          onConfirm={() => act(() => postApi.deleteComment(acting.comment.id), () => {
            setRemoved((r) => [...r, acting.comment.id])
            if (!acting.comment.isPending) onCount(-1)
            setMessage({ kind: 'success', text: 'Your comment was deleted.' })
          }, "We couldn't delete your comment.")}>
          <p>It will disappear straight away. This can't be undone.</p>
        </ConfirmDialog>
      )}
      {acting?.action === 'report' && (
        <ReportDialog noun="comment" busy={busy} onCancel={() => setActing(undefined)}
          onReport={(reason, note) => act(() => postApi.reportComment(acting.comment.id, reason, note),
            () => setMessage({ kind: 'success', text: 'Thank you for telling us. A moderator will look at this comment.' }),
            "We couldn't send your report.")} />
      )}
      {acting?.action === 'block' && (
        <ConfirmDialog title={`Block ${acting.comment.author.displayName}?`} confirmLabel="Block" busyLabel="Blocking…"
          busy={busy} onCancel={() => setActing(undefined)}
          onConfirm={() => act(() => postApi.blockCommentAuthor(acting.comment.id),
            () => onBlocked(`You blocked ${acting.comment.author.displayName}.`),
            `We couldn't block ${acting.comment.author.displayName}.`)}>
          <p>You won't see each other's posts or comments anywhere in The Village.</p>
        </ConfirmDialog>
      )}
    </section>
  )
}

function CommentItem({ comment, onLike, onAction, ref }: {
  comment: Comment
  onLike: () => void
  onAction: (action: ContentAction) => void
  ref?: React.Ref<HTMLElement>
}) {
  const headingId = useId()
  const name = comment.author.displayName
  return (
    <article ref={ref} tabIndex={-1} className="comment" aria-labelledby={headingId}>
      <header className="post-meta">
        <h3 id={headingId} className="post-author">{name}</h3>
        <span className="muted">
          <time dateTime={comment.createdAt} title={new Date(comment.createdAt).toLocaleString()}>{timeAgo(comment.createdAt)}</time>
          {comment.editedAt && <> · Edited</>}
        </span>
        {comment.isPending && <span className="post-pending">Awaiting review</span>}
        {comment.isRejected && <span className="post-pending post-rejected">Not approved</span>}
        <ActionsMenu label={`More actions for ${name}'s comment`} items={actionsFor(comment.isMine, 'comment', name, !comment.isFormerMember)}
          onSelect={onAction} />
      </header>
      {comment.body && <p className="post-body">{comment.body}</p>}
      <PostImages images={comment.images} owner={`${name}'s comment`} />
      {comment.isPending
        ? <p className="post-pending-note">Only you can see this until a moderator has checked it.</p>
        : comment.isRejected
          ? (
            <div className="post-pending-note">
              <p>A moderator didn't approve this comment, so only you can see it. Edit it to send it for review again.</p>
              {comment.rejectionReason && <p>Reason: {comment.rejectionReason}</p>}
            </div>
          )
          : <LikeButton liked={comment.isLiked} count={comment.likeCount} what={`${name}'s comment`} onToggle={onLike} />}
    </article>
  )
}
