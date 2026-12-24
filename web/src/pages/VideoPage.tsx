import { useId, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ApiError, type ReportReason, type VideoDetails } from '@village/client/api/types'
import { joinToWatch } from '@village/client/api/videoFeedApi'
import { postError, timeAgo } from '@village/client/lib/postText'
import { VIDEO_DESCRIPTION_MAX, VIDEO_TITLE_MAX } from '@village/client/lib/videoRules'
import { communityApi } from '../api/communityApi'
import { videoFeedApi } from '../api/videoFeedApi'
import { Alert } from '../components/Alert'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { ReportDialog } from '../components/ReportDialog'
import { Skeleton } from '../components/Skeleton'
import { CommentThread } from '../components/VideoComments'
import { VideoPagePlayer } from '../components/VideoPagePlayer'
import { useLoad } from '../lib/useLoad'
import { FEED_TEXT } from '../lib/videoFeedText'
import { VIDEO_PAGE_TEXT as T } from '../lib/videoPageText'

type Message = { kind: 'error' | 'success'; text: string }

// Plain words for an error: the API's own message for a refusal, otherwise the usual wording.
const errorText = (err: unknown) => (err instanceof ApiError && err.status >= 400 && err.status < 500 ? err.message : postError(err))

/**
 * /videos/:id (SPEC.md Sprint 5, story 52): one video, the page a Share link opens.
 * - A member: the player, title, uploader, community (a link), how long ago, length, views and the
 *   description; Like, Share and Report; the comments below. A view counts after 3 seconds of playing.
 * - Not a member of its community: only "Join {community} to watch" and Join; after joining, the video
 *   loads in place. Anything else: "This video isn't available."
 * - The uploader: Edit (title and description, screened again) and Delete (asks first).
 */
export function VideoPage() {
  const { id = '' } = useParams()
  const { data, error, loading, retry } = useLoad(`video:${id}`, () => videoFeedApi.video(id))
  return <main className="video-page-main">{content()}</main>

  function content() {
    if (loading) return <Skeleton label={T.loading} lines={4} />
    if (error !== undefined) {
      const join = joinToWatch(error)
      if (join) return <JoinToWatch communityId={join.communityId} communityName={join.communityName} onJoined={retry} />
      if (error instanceof ApiError && error.status === 404) return <Unavailable />
      return (
        <Alert kind="error">
          {T.loadFailed} <button type="button" className="link-button" onClick={retry}>{FEED_TEXT.tryAgain}</button>
        </Alert>
      )
    }
    return data ? <Video key={data.id} initial={data} /> : null
  }
}

function Unavailable() {
  return (
    <section className="video-page-message" aria-labelledby="video-unavailable">
      <h1 id="video-unavailable">{T.unavailable}</h1>
      <p>{T.unavailableBody}</p>
      <Link className="btn btn-primary" to="/home">{T.backHome}</Link>
    </section>
  )
}

function JoinToWatch({ communityId, communityName, onJoined }: { communityId: string; communityName: string; onJoined: () => void }) {
  const [busy, setBusy] = useState(false)
  const [failed, setFailed] = useState(false)

  async function join() {
    setBusy(true)
    setFailed(false)
    try {
      await communityApi.joinCommunity(communityId)
      onJoined()
    } catch {
      setFailed(true)
      setBusy(false)
    }
  }

  return (
    <section className="video-page-message" aria-labelledby="video-join">
      <h1 id="video-join">{T.joinToWatch(communityName)}</h1>
      <p>{T.joinBody}</p>
      {failed && <Alert kind="error">{T.joinFailed}</Alert>}
      <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void join()}>
        {busy ? T.joining : T.join(communityName)}
      </button>
    </section>
  )
}

function Video({ initial }: { initial: VideoDetails }) {
  const navigate = useNavigate()
  const [video, setVideo] = useState(initial)
  const [message, setMessage] = useState<Message>()
  const [reporting, setReporting] = useState(false)
  const [editing, setEditing] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [busy, setBusy] = useState(false)
  const community = video.communityName ?? ''

  async function toggleLike() {
    const before = video
    const liked = !video.isLiked
    setVideo({ ...video, isLiked: liked, likeCount: video.likeCount + (liked ? 1 : -1) })
    try {
      const r = liked ? await videoFeedApi.like(video.id) : await videoFeedApi.unlike(video.id)
      setVideo((v) => ({ ...v, isLiked: r.isLiked, likeCount: r.likeCount }))
    } catch {
      setVideo(before)
      setMessage({ kind: 'error', text: FEED_TEXT.likeFailed })
    }
  }

  async function share() {
    try {
      await navigator.clipboard.writeText(`${window.location.origin}/videos/${video.id}`)
      setMessage({ kind: 'success', text: FEED_TEXT.shared(community) })
    } catch {
      setMessage({ kind: 'error', text: FEED_TEXT.shareFailed })
    }
  }

  async function report(reason: ReportReason, note: string) {
    setBusy(true)
    try {
      await videoFeedApi.report(video.id, reason, note || undefined)
      setMessage({ kind: 'success', text: FEED_TEXT.reported })
    } catch (err) {
      setMessage({ kind: 'error', text: errorText(err) })
    } finally {
      setBusy(false)
      setReporting(false)
    }
  }

  async function remove() {
    setBusy(true)
    try {
      await videoFeedApi.deleteVideo(video.id)
      navigate(`/communities/${video.communityId}`, { replace: true })
    } catch (err) {
      setDeleting(false)
      setBusy(false)
      setMessage({ kind: 'error', text: err instanceof ApiError && err.status < 500 ? err.message : T.deleteFailed })
    }
  }

  function watched() {
    videoFeedApi.recordView(video.id).then((r) => setVideo((v) => ({ ...v, viewCount: r.viewCount })), () => {})
  }

  const when = video.publishedAt ?? video.createdAt
  return (
    <article className="video-page" aria-labelledby="video-title">
      <VideoPagePlayer videoId={video.id} title={video.title} poster={video.thumbnailUrl} onWatched={watched} />

      {video.isMine && video.status !== 'published' && (
        <p className="video-page-status">{T.status[video.status] ?? T.status.other}</p>
      )}

      {editing ? (
        <EditVideo video={video} onCancel={() => setEditing(false)}
          onSaved={(v) => {
            setVideo((old) => ({ ...old, ...v }))
            setEditing(false)
            setMessage({ kind: 'success', text: v.status === 'published' ? T.savedNote : T.savedForReview })
          }} />
      ) : (
        <>
          <h1 id="video-title" className="video-page-title">{video.title}</h1>
          <p className="video-page-meta">
            {T.by(video.author.displayName)}
            {' · '}<Link to={`/communities/${video.communityId}`}>{community}</Link>
            {' · '}{timeAgo(when)}{video.editedAt && <> ({T.edited})</>}
            {video.durationSeconds !== null && <>{' · '}{T.length(video.durationSeconds)}</>}
            {' · '}{T.views(video.viewCount)}
          </p>
          {video.description && <p className="video-page-description">{video.description}</p>}
        </>
      )}

      <div className="video-page-actions">
        <button type="button" className="btn btn-secondary" aria-pressed={video.isLiked} onClick={() => void toggleLike()}
          aria-label={video.isLiked ? FEED_TEXT.unlike(video.title, video.likeCount) : FEED_TEXT.like(video.title, video.likeCount)}>
          <span aria-hidden="true">{video.isLiked ? '♥' : '♡'} {video.likeCount}</span>
        </button>
        <button type="button" className="btn btn-secondary" onClick={() => void share()} aria-label={FEED_TEXT.share(video.title)}>Share</button>
        {video.isMine ? (
          <>
            {!editing && <button type="button" className="btn btn-secondary" onClick={() => setEditing(true)}>{T.edit}</button>}
            <button type="button" className="btn btn-secondary" onClick={() => setDeleting(true)}>{T.delete}</button>
          </>
        ) : (
          <button type="button" className="btn btn-secondary" onClick={() => setReporting(true)}>{FEED_TEXT.report}</button>
        )}
      </div>
      <div aria-live="polite">{message && <Alert kind={message.kind}>{message.text}</Alert>}</div>

      <section className="video-page-comments" aria-labelledby="video-comments">
        <h2 id="video-comments">{T.comments(video.commentCount)}</h2>
        <CommentThread videoId={video.id} communityName={community}
          onAdded={() => setVideo((v) => ({ ...v, commentCount: v.commentCount + 1 }))} />
      </section>

      {reporting && <ReportDialog noun="video" busy={busy} onCancel={() => setReporting(false)} onReport={(r, n) => void report(r, n)} />}
      {deleting && (
        <ConfirmDialog title={T.deleteTitle} confirmLabel={T.delete} busyLabel={T.deleting} busy={busy}
          onCancel={() => setDeleting(false)} onConfirm={() => void remove()}>
          <p>{T.deleteBody}</p>
        </ConfirmDialog>
      )}
    </article>
  )
}

function EditVideo({ video, onSaved, onCancel }: { video: VideoDetails; onSaved: (v: VideoDetails) => void; onCancel: () => void }) {
  const [title, setTitle] = useState(video.title)
  const [description, setDescription] = useState(video.description ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const [askDetails, setAskDetails] = useState(false)
  const ids = useId()

  async function save(confirmed = false) {
    setBusy(true)
    setError(undefined)
    try {
      onSaved(await videoFeedApi.editVideo(video.id, { title, description: description || null, confirmed }))
    } catch (err) {
      if (err instanceof ApiError && err.title === 'PersonalDetailsWarning') setAskDetails(true)
      else setError(errorText(err))
      setBusy(false)
    }
  }

  return (
    <form className="video-page-edit" aria-labelledby="video-edit-title" onSubmit={(e) => { e.preventDefault(); void save() }}>
      <h1 id="video-edit-title">{T.editHeading}</h1>
      {error && <Alert kind="error">{error}</Alert>}
      <div className="field">
        <label htmlFor={`${ids}-title`}>{T.title}</label>
        <input id={`${ids}-title`} value={title} maxLength={VIDEO_TITLE_MAX} onChange={(e) => setTitle(e.target.value)} />
      </div>
      <div className="field">
        <label htmlFor={`${ids}-description`}>{T.description}</label>
        <textarea id={`${ids}-description`} value={description} rows={4} maxLength={VIDEO_DESCRIPTION_MAX} onChange={(e) => setDescription(e.target.value)} />
      </div>
      <div className="dialog-actions">
        <button type="button" className="btn btn-secondary" onClick={onCancel}>{T.cancel}</button>
        <button type="submit" className="btn btn-primary" disabled={busy}>{busy ? T.saving : T.save}</button>
      </div>
      {askDetails && (
        <ConfirmDialog title={T.detailsTitle} confirmLabel={T.saveAnyway} busyLabel={T.saving} busy={busy} confirmVariant="primary"
          cancelLabel="Go back and edit" onCancel={() => setAskDetails(false)} onConfirm={() => { setAskDetails(false); void save(true) }}>
          <p>{T.detailsBody}</p>
        </ConfirmDialog>
      )}
    </form>
  )
}
