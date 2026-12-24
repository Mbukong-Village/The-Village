import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import { settingsApi } from '../api/settingsApi'
import { breakDue, keepWatching, onPlay, onStop, startBreakTimer } from '../lib/breakTimer'
import { ApiError, type FeedVideo, type ReportReason } from '@village/client/api/types'
import { postError } from '@village/client/lib/postText'
import { videoFeedApi } from '../api/videoFeedApi'
import { prefersReducedMotion } from '../lib/motion'
import { FEED_TEXT } from '../lib/videoFeedText'
import { ActionsMenu } from './ActionsMenu'
import { ConfirmDialog } from './ConfirmDialog'
import { FeedPlayer } from './FeedPlayer'
import { ReportDialog } from './ReportDialog'
import { VideoComments } from './VideoComments'

type Notice = { kind: 'error' | 'info'; text: string; undo?: () => void }
type MenuAction = 'report' | 'block' | 'notInterested'
const UNDO_MS = 6000

type Load = 'loading' | 'ready' | 'failed'

/**
 * The swipe feed on /home (SPEC.md Sprint 5, "The swipe feed (web)"): one video at a time, filling the
 * screen, snapping as you scroll or swipe. The video mostly in view is "current": it plays (FeedPlayer)
 * and the next one is given its source early; the rest show only their thumbnail.
 * Move with a swipe, the wheel, the arrow keys or Page Up/Down, or the Next / Previous buttons. Likes
 * change at once and go back if saving fails. More videos load as the end comes near; at the end there's
 * "You're all caught up" (or "Join a community" when nothing is joined).
 * Each video also has Comments (a panel), Share (copies the in-app link), and a ⋯ menu: Report, Block the
 * creator (asks first; their videos leave the feed at once) and Not interested (gone at once, with Undo).
 * After 20 minutes of playing time the video pauses and "Take a break?" offers Keep watching or Go to
 * Family (lib/breakTimer), unless the person switched reminders off in /settings.
 */
export function VideoFeed() {
  const [items, setItems] = useState<FeedVideo[]>([])
  const [cursor, setCursor] = useState<string | null>(null)
  const [load, setLoad] = useState<Load>('loading')
  const [joinedNothing, setJoinedNothing] = useState(false)
  const [loadingMore, setLoadingMore] = useState(false)
  const [current, setCurrent] = useState(0)
  const [notice, setNotice] = useState<Notice | null>(null)
  const [commentsFor, setCommentsFor] = useState<FeedVideo | null>(null)
  const [reporting, setReporting] = useState<FeedVideo | null>(null)
  const [blocking, setBlocking] = useState<FeedVideo | null>(null)
  const [busy, setBusy] = useState(false)
  const commentButtons = useRef(new Map<string, HTMLButtonElement | null>())
  const noticeTimer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const [reminders, setReminders] = useState(true)
  const [onBreak, setOnBreak] = useState(false)
  const breakTimer = useRef(startBreakTimer())
  const keepWatchingButton = useRef<HTMLButtonElement>(null)

  // The reminder setting (on unless switched off; on if it can't be read).
  useEffect(() => {
    let cancelled = false
    settingsApi.getSettings().then((s) => { if (!cancelled) setReminders(s.breakReminders) }).catch(() => {})
    return () => { cancelled = true }
  }, [])

  const playingChange = useCallback((playing: boolean) => {
    const now = Date.now()
    breakTimer.current = playing ? onPlay(breakTimer.current, now) : onStop(breakTimer.current, now)
  }, [])

  // Checked every second while the reminder is on.
  useEffect(() => {
    if (!reminders || onBreak) return
    const id = setInterval(() => { if (breakDue(breakTimer.current, Date.now())) setOnBreak(true) }, 1000)
    return () => clearInterval(id)
  }, [reminders, onBreak])

  useEffect(() => { if (onBreak) keepWatchingButton.current?.focus() }, [onBreak])

  function resume() {
    breakTimer.current = keepWatching(breakTimer.current, Date.now())
    setOnBreak(false)
  }
  const [attempt, setAttempt] = useState(0)
  const sections = useRef<(HTMLElement | null)[]>([])

  // First page (again after Try again).
  useEffect(() => {
    let cancelled = false
    videoFeedApi.feed()
      .then((page) => {
        if (cancelled) return
        setItems(page.items)
        setCursor(page.nextCursor)
        setJoinedNothing(page.joinedNothing)
        setCurrent(0)
        setLoad('ready')
      })
      .catch(() => { if (!cancelled) setLoad('failed') })
    return () => { cancelled = true }
  }, [attempt])

  // The next page, when the current video is near the end. A cursor that has run out starts again.
  const loadMore = useCallback(async () => {
    if (!cursor || loadingMore) return
    setLoadingMore(true)
    try {
      const page = await videoFeedApi.feed(cursor)
      setItems((all) => [...all, ...page.items.filter((v) => !all.some((x) => x.videoId === v.videoId))])
      setCursor(page.nextCursor)
    } catch (err) {
      if (err instanceof ApiError && err.title === 'CursorInvalid') retry()
    } finally {
      setLoadingMore(false)
    }
  }, [cursor, loadingMore])

  function retry() {
    setLoad('loading')
    setAttempt((a) => a + 1)
  }

  // Showing a video: the next page starts loading when three or fewer are left.
  const show = useCallback((index: number) => {
    setCurrent(index)
    if (index >= items.length - 3) void loadMore()
  }, [items.length, loadMore])

  // Which video is mostly (60%) in view.
  useEffect(() => {
    if (load !== 'ready' || typeof IntersectionObserver === 'undefined') return
    const observer = new IntersectionObserver((entries) => {
      for (const e of entries)
        if (e.isIntersecting && e.intersectionRatio >= 0.6) show(Number((e.target as HTMLElement).dataset.index))
    }, { threshold: [0.6] })
    sections.current.forEach((s) => s && observer.observe(s))
    return () => observer.disconnect()
  }, [load, items.length, show])

  const go = useCallback((index: number) => {
    const last = items.length // the end card
    const to = Math.max(0, Math.min(index, last))
    show(to)
    sections.current[to]?.scrollIntoView?.({ behavior: prefersReducedMotion() ? 'auto' : 'smooth', block: 'start' })
  }, [items.length, show])

  // Keys: arrows and Page Up/Down, unless typing somewhere.
  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      const t = e.target as HTMLElement | null
      if (t && (t.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName))) return
      // Menus and dialogs use the arrow keys themselves.
      if (t?.closest?.('[role=menu], [role=dialog], [role=alertdialog]') || commentsFor || reporting || blocking || onBreak) return
      if (e.key === 'ArrowDown' || e.key === 'PageDown') { e.preventDefault(); go(current + 1) }
      else if (e.key === 'ArrowUp' || e.key === 'PageUp') { e.preventDefault(); go(current - 1) }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [current, go, commentsFor, reporting, blocking, onBreak])

  useEffect(() => () => clearTimeout(noticeTimer.current), [])

  function say(n: Notice) {
    clearTimeout(noticeTimer.current)
    setNotice(n)
    noticeTimer.current = setTimeout(() => setNotice(null), n.undo ? UNDO_MS : UNDO_MS * 1.5)
  }

  const update = (videoId: string, v: Partial<FeedVideo>) =>
    setItems((all) => all.map((x) => (x.videoId === videoId ? { ...x, ...v } : x)))

  function closeComments() {
    const id = commentsFor?.videoId
    setCommentsFor(null)
    if (id) commentButtons.current.get(id)?.focus()
  }

  async function share(video: FeedVideo) {
    try {
      await navigator.clipboard.writeText(`${window.location.origin}/videos/${video.videoId}`)
      say({ kind: 'info', text: FEED_TEXT.shared(video.communityName) })
    } catch {
      say({ kind: 'error', text: FEED_TEXT.shareFailed })
    }
  }

  async function report(reason: ReportReason, note: string) {
    if (!reporting) return
    setBusy(true)
    try {
      await videoFeedApi.report(reporting.videoId, reason, note || undefined)
      setReporting(null)
      say({ kind: 'info', text: FEED_TEXT.reported })
    } catch (err) {
      setReporting(null)
      say({ kind: 'error', text: postError(err) })
    } finally { setBusy(false) }
  }

  async function block() {
    if (!blocking) return
    const video = blocking
    setBusy(true)
    try {
      await videoFeedApi.blockCreator(video.videoId)
      setBlocking(null)
      setItems((all) => all.filter((x) => x.creatorId !== video.creatorId))
      say({ kind: 'info', text: FEED_TEXT.blocked(video.creatorDisplayName) })
    } catch (err) {
      setBlocking(null)
      say({ kind: 'error', text: postError(err) })
    } finally { setBusy(false) }
  }

  // Gone at once; Undo puts it back where it was.
  async function notInterested(video: FeedVideo) {
    const at = items.findIndex((x) => x.videoId === video.videoId)
    setItems((all) => all.filter((x) => x.videoId !== video.videoId))
    try {
      await videoFeedApi.notInterested(video.videoId)
      say({ kind: 'info', text: FEED_TEXT.hidden, undo: () => void undoNotInterested(video, at) })
    } catch {
      setItems((all) => insertAt(all, video, at))
      say({ kind: 'error', text: FEED_TEXT.actionFailed })
    }
  }

  async function undoNotInterested(video: FeedVideo, at: number) {
    setNotice(null)
    try {
      await videoFeedApi.undoNotInterested(video.videoId)
      setItems((all) => insertAt(all, video, at))
      go(at)
    } catch {
      say({ kind: 'error', text: FEED_TEXT.actionFailed })
    }
  }

  function onMenu(video: FeedVideo, action: MenuAction) {
    if (action === 'report') setReporting(video)
    else if (action === 'block') setBlocking(video)
    else void notInterested(video)
  }

  async function toggleLike(video: FeedVideo) {
    const was = video
    const liking = !video.isLiked
    update(video.videoId, { isLiked: liking, likeCount: Math.max(0, video.likeCount + (liking ? 1 : -1)) })
    try {
      const r = liking ? await videoFeedApi.like(video.videoId) : await videoFeedApi.unlike(video.videoId)
      update(video.videoId, { isLiked: r.isLiked, likeCount: r.likeCount })
    } catch {
      update(video.videoId, { isLiked: was.isLiked, likeCount: was.likeCount })
      say({ kind: 'error', text: FEED_TEXT.likeFailed })
    }
  }

  if (load === 'loading') return <p className="feed-status" role="status">{FEED_TEXT.loading}</p>
  if (load === 'failed') return (
    <div className="feed-status" role="alert">
      <p>{FEED_TEXT.loadFailed}</p>
      <button type="button" className="btn btn-primary" onClick={retry}>{FEED_TEXT.tryAgain}</button>
    </div>
  )

  const showing = items[current]
  return (
    <div className="feed-list">
      <p className="visually-hidden" aria-live="polite">
        {showing ? FEED_TEXT.nowShowing(current + 1, showing.title, showing.communityName) : ''}
      </p>
      {notice && (
        <div className="feed-toast" role={notice.kind === 'error' ? 'alert' : 'status'}>
          <span>{notice.text}</span>
          {notice.undo && <button type="button" className="link-button" onClick={notice.undo}>{FEED_TEXT.undo}</button>}
        </div>
      )}

      {items.map((v, i) => (
        <section key={v.videoId} className="feed-item" data-index={i} ref={(el) => { sections.current[i] = el }}
          aria-label={FEED_TEXT.region(i + 1, v.title, v.communityName)}>
          <FeedPlayer video={v} active={i === current && !onBreak} load={i === current || i === current + 1} onPlayingChange={i === current ? playingChange : undefined} />
          <div className="feed-info">
            <h2 className="feed-title">{v.title}</h2>
            <p className="feed-meta">{FEED_TEXT.by(v.creatorDisplayName)} · {v.communityName}</p>
          </div>
          <div className="feed-actions">
            <button type="button" className="feed-icon-button feed-action" aria-pressed={v.isLiked} onClick={() => void toggleLike(v)}
              aria-label={v.isLiked ? FEED_TEXT.unlike(v.title, v.likeCount) : FEED_TEXT.like(v.title, v.likeCount)}>
              <span aria-hidden="true">{v.isLiked ? '♥' : '♡'}</span>
              <span className="feed-count" aria-hidden="true">{v.likeCount}</span>
            </button>
            <button type="button" className="feed-icon-button feed-action" ref={(el) => { commentButtons.current.set(v.videoId, el) }}
              onClick={() => setCommentsFor(v)} aria-label={FEED_TEXT.commentsButton(v.title, v.commentCount)}>
              <span aria-hidden="true">💬</span>
              <span className="feed-count" aria-hidden="true">{v.commentCount}</span>
            </button>
            <button type="button" className="feed-icon-button" onClick={() => void share(v)} aria-label={FEED_TEXT.share(v.title)}>
              <span aria-hidden="true">↗</span>
            </button>
            <ActionsMenu<MenuAction> label={FEED_TEXT.more(v.title)} buttonClassName="feed-icon-button"
              items={[
                { action: 'report', label: FEED_TEXT.report },
                { action: 'block', label: FEED_TEXT.block(v.creatorDisplayName) },
                { action: 'notInterested', label: FEED_TEXT.notInterested },
              ]}
              onSelect={(a) => onMenu(v, a)} />
          </div>
        </section>
      ))}

      <section className="feed-item feed-end" data-index={items.length} ref={(el) => { sections.current[items.length] = el }}
        aria-label={joinedNothing ? FEED_TEXT.joinNothing : FEED_TEXT.caughtUp}>
        {loadingMore || cursor ? <p role="status">{FEED_TEXT.loading}</p>
          : joinedNothing ? (
            <div className="feed-end-card">
              <h2>{FEED_TEXT.joinNothing}</h2>
              <p>{FEED_TEXT.joinNothingBody}</p>
              <Link className="btn btn-primary" to="/communities?tab=discover">{FEED_TEXT.discover}</Link>
            </div>
          ) : (
            <div className="feed-end-card">
              <h2>{FEED_TEXT.caughtUp}</h2>
              <p>{FEED_TEXT.caughtUpBody}</p>
              <Link className="btn btn-primary" to="/communities">{FEED_TEXT.yourCommunities}</Link>
            </div>
          )}
      </section>

      {onBreak && (
        <div className="overlay" onKeyDown={(e) => { if (e.key === 'Escape') { e.preventDefault(); resume() } }}>
          <div className="dialog feed-break" role="dialog" aria-modal="true" aria-labelledby="feed-break-title" aria-describedby="feed-break-body">
            <h2 id="feed-break-title">{FEED_TEXT.breakTitle}</h2>
            <p id="feed-break-body">{FEED_TEXT.breakBody}</p>
            <div className="dialog-actions">
              <button ref={keepWatchingButton} type="button" className="btn btn-secondary" onClick={resume}>{FEED_TEXT.keepWatching}</button>
              <Link className="btn btn-primary" to="/dashboard">{FEED_TEXT.goToFamily}</Link>
            </div>
          </div>
        </div>
      )}
      {commentsFor && (
        <VideoComments video={commentsFor} onClose={closeComments}
          onAdded={() => update(commentsFor.videoId, { commentCount: (items.find((x) => x.videoId === commentsFor.videoId)?.commentCount ?? 0) + 1 })} />
      )}
      {reporting && <ReportDialog noun="video" busy={busy} onCancel={() => setReporting(null)} onReport={(r, n) => void report(r, n)} />}
      {blocking && (
        <ConfirmDialog title={FEED_TEXT.blockTitle(blocking.creatorDisplayName)} confirmLabel={FEED_TEXT.blockConfirm}
          busyLabel={FEED_TEXT.blocking} busy={busy} onCancel={() => setBlocking(null)} onConfirm={() => void block()}>
          <p>{FEED_TEXT.blockBody}</p>
        </ConfirmDialog>
      )}

      <nav className="feed-steps" aria-label="Move through videos">
        <button type="button" className="feed-icon-button" onClick={() => go(current - 1)} disabled={current === 0} aria-label={FEED_TEXT.previous}>
          <span aria-hidden="true">▲</span>
        </button>
        <button type="button" className="feed-icon-button" onClick={() => go(current + 1)} disabled={current >= items.length} aria-label={FEED_TEXT.next}>
          <span aria-hidden="true">▼</span>
        </button>
      </nav>
    </div>
  )
}

function insertAt(all: FeedVideo[], video: FeedVideo, at: number) {
  if (all.some((x) => x.videoId === video.videoId)) return all
  const copy = [...all]
  copy.splice(Math.min(Math.max(at, 0), copy.length), 0, video)
  return copy
}
