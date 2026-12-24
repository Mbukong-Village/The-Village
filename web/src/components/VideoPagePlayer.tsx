import { useEffect, useRef, useState } from 'react'
import type { FeedPlayback } from '@village/client/api/types'
import { videoFeedApi } from '../api/videoFeedApi'
import { attachHls } from '../lib/hlsPlayback'
import { FEED_TEXT } from '../lib/videoFeedText'

/**
 * The player on a video's page (SPEC.md story 52): the browser's own controls, the thumbnail as poster,
 * inline on phones, and it waits for Play. Quality follows the connection (hls.js or the phone's own
 * HLS). An expired link is renewed once without a message; any other failure says so, with Try again.
 * `onWatched` is called once, after 3 seconds of playing (the view count).
 */
export function VideoPagePlayer({ videoId, title, poster, onWatched }: {
  videoId: string; title: string; poster: string | null; onWatched: () => void
}) {
  const ref = useRef<HTMLVideoElement>(null)
  const [playback, setPlayback] = useState<FeedPlayback | null>(null)
  const [failed, setFailed] = useState(false)
  const [attempt, setAttempt] = useState(0)
  const quietRetry = useRef(false)
  const watched = useRef(false)

  useEffect(() => {
    const el = ref.current
    if (!el) return
    let detach: (() => void) | undefined
    let cancelled = false
    let current: FeedPlayback | null = null
    const fail = () => {
      if (cancelled) return
      if (current && Date.parse(current.expiresAt) <= Date.now() && !quietRetry.current) {
        quietRetry.current = true
        setAttempt((a) => a + 1)
      } else setFailed(true)
    }
    videoFeedApi.playback(videoId)
      .then(async (p) => {
        if (cancelled) return
        current = p
        setPlayback(p)
        detach = await attachHls(el, p.playlistUrl, fail)
        if (cancelled) detach()
      })
      .catch(() => { if (!cancelled) setFailed(true) })
    el.addEventListener('error', fail)
    return () => { cancelled = true; el.removeEventListener('error', fail); detach?.() }
  }, [videoId, attempt])

  function onTimeUpdate() {
    if (watched.current || (ref.current?.currentTime ?? 0) < 3) return
    watched.current = true
    onWatched()
  }

  function tryAgain() {
    quietRetry.current = false
    setFailed(false)
    setAttempt((a) => a + 1)
  }

  return (
    <div className="video-page-player">
      <video ref={ref} className="video-page-video" controls playsInline preload="metadata" poster={poster ?? undefined}
        aria-label={title} onTimeUpdate={onTimeUpdate}>
        {playback?.captions.map((t) => <track key={t.language} kind="captions" srcLang={t.language} label={t.label} src={t.url} />)}
      </video>
      {failed && (
        <div className="feed-player-error" role="alert">
          <p>{FEED_TEXT.playbackFailed}</p>
          <button type="button" className="btn btn-primary" onClick={tryAgain}>{FEED_TEXT.tryAgain}</button>
        </div>
      )}
    </div>
  )
}
