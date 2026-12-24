import { useEffect, useRef, useState } from 'react'
import type { FeedVideo, VideoComment } from '@village/client/api/types'
import { COMMENT_MAX } from '@village/client/lib/postRules'
import { videoFeedApi } from '../api/videoFeedApi'
import { FEED_TEXT } from '../lib/videoFeedText'
import { TextComposer } from './PostComposer'

/**
 * The comments panel that slides up over a feed video (SPEC.md "The swipe feed (web)"): the comments,
 * oldest first, and the comment form (house rules, personal details and screening as for post comments).
 * Escape or Close shuts it; the feed puts focus back on the Comments button.
 */
export function VideoComments({ video, onClose, onAdded }: {
  video: FeedVideo
  onClose: () => void
  onAdded: (comment: VideoComment) => void
}) {
  const close = useRef<HTMLButtonElement>(null)

  useEffect(() => { close.current?.focus() }, [])

  // Escape closes the panel wherever focus is: sending a comment disables its button for a moment, and
  // a disabled button loses focus, so a key handler on the panel itself would miss it. A dialog opened
  // inside (the house rules, "Post anyway?") handles its own Escape first.
  useEffect(() => {
    function onKeyDown(e: KeyboardEvent) {
      if (e.key !== 'Escape' || e.defaultPrevented) return
      if ((e.target as Element | null)?.closest?.('[role=alertdialog]') || document.querySelector('[role=alertdialog]')) return
      e.preventDefault()
      onClose()
    }
    document.addEventListener('keydown', onKeyDown)
    return () => document.removeEventListener('keydown', onKeyDown)
  }, [onClose])

  return (
    <div className="overlay feed-sheet-overlay" onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div className="feed-sheet" role="dialog" aria-modal="true" aria-labelledby="feed-sheet-title">
        <div className="feed-sheet-head">
          <h2 id="feed-sheet-title">{FEED_TEXT.commentsOn(video.title)}</h2>
          <button ref={close} type="button" className="btn btn-secondary" onClick={onClose}>{FEED_TEXT.close}</button>
        </div>
        <CommentThread videoId={video.videoId} communityName={video.communityName} onAdded={onAdded} bodyClassName="feed-sheet-body" />
      </div>
    </div>
  )
}

/**
 * A video's comments, oldest first, 50 at a time with Show more, and the form to add one. Used by the
 * feed's panel and by the video's page (/videos/:id).
 */
export function CommentThread({ videoId, communityName, onAdded, bodyClassName }: {
  videoId: string
  communityName: string
  onAdded: (comment: VideoComment) => void
  bodyClassName?: string
}) {
  const [comments, setComments] = useState<VideoComment[]>()
  const [cursor, setCursor] = useState<string | null>(null)
  const [failed, setFailed] = useState(false)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    let cancelled = false
    videoFeedApi.comments(videoId)
      .then((page) => { if (!cancelled) { setComments(page.items); setCursor(page.nextCursor); setFailed(false) } })
      .catch(() => { if (!cancelled) setFailed(true) })
    return () => { cancelled = true }
  }, [videoId, attempt])

  async function more() {
    if (!cursor) return
    try {
      const page = await videoFeedApi.comments(videoId, cursor)
      setComments((all) => [...(all ?? []), ...page.items])
      setCursor(page.nextCursor)
    } catch { setFailed(true) }
  }

  return (
    <>
      <div className={bodyClassName}>
        {failed ? (
          <div role="alert">
            <p>{FEED_TEXT.commentsFailed}</p>
            <button type="button" className="btn btn-primary" onClick={() => { setFailed(false); setAttempt((a) => a + 1) }}>{FEED_TEXT.tryAgain}</button>
          </div>
        ) : !comments ? (
          <p role="status">{FEED_TEXT.commentsLoading}</p>
        ) : comments.length === 0 ? (
          <p>{FEED_TEXT.noComments}</p>
        ) : (
          <ul className="feed-comment-list">
            {comments.map((c) => (
              <li key={c.id} className="feed-comment">
                <p className="feed-comment-author">{c.author.displayName}{c.isPending && <> · {FEED_TEXT.pendingComment}</>}</p>
                <p className="feed-comment-body">{c.body}</p>
              </li>
            ))}
          </ul>
        )}
        {cursor && !failed && <button type="button" className="btn btn-secondary" onClick={() => void more()}>{FEED_TEXT.moreComments}</button>}
      </div>

      <TextComposer<VideoComment> noun="comment" max={COMMENT_MAX} communityName={communityName}
        label={FEED_TEXT.writeComment} rows={2} clearOnSave submitLabel={FEED_TEXT.sendComment} busyLabel={FEED_TEXT.sending}
        save={(r) => videoFeedApi.addComment(videoId, r)}
        doneText={(c) => (c.isPending ? FEED_TEXT.commentHeld : FEED_TEXT.commentAdded)}
        onSaved={(c) => { setComments((all) => [...(all ?? []), c]); onAdded(c) }} />
    </>
  )
}
