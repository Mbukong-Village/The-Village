import { useEffect, useRef, useState } from 'react'
import type { FeedPlayback, FeedVideo } from '@village/client/api/types'
import { videoFeedApi } from '../api/videoFeedApi'
import { setFeedUnmuted, useFeedUnmuted } from '../lib/feedSound'
import { attachHls } from '../lib/hlsPlayback'
import { autoplayAllowed } from '../lib/motion'
import { FEED_TEXT } from '../lib/videoFeedText'

type Status = 'idle' | 'loading' | 'ready' | 'failed'

/**
 * One video in the swipe feed (SPEC.md Sprint 5, "The swipe feed (web)").
 * - `load`: the feed gives a source only to the current and the next video; the rest show their
 *   thumbnail (the poster) and hold nothing.
 * - `active`: the one video mostly in view. It plays (muted until the person unmutes, which the rest of
 *   the feed remembers) unless they've paused it, or asked for less motion or to save data, in which
 *   case it waits for Play. Every other video is paused.
 * - Failure: "This video couldn't play." with Try again, which asks for a new link. An expired link is
 *   renewed once without a message.
 */
export function FeedPlayer({ video, active, load, onPlayingChange }: {
  video: FeedVideo; active: boolean; load: boolean
  /** Told when this video starts or stops playing (the take-a-break count). */
  onPlayingChange?: (playing: boolean) => void
}) {
  const ref = useRef<HTMLVideoElement>(null)
  const unmuted = useFeedUnmuted()
  const [playback, setPlayback] = useState<FeedPlayback | null>(null)
  const [status, setStatus] = useState<Status>('idle')
  const [attempt, setAttempt] = useState(0)
  const [paused, setPaused] = useState(true)
  const [userPaused, setUserPaused] = useState(false)
  const [userStarted, setUserStarted] = useState(false)
  const [captionsOn, setCaptionsOn] = useState(false)
  const quietRetry = useRef(false)
  const playbackRef = useRef<FeedPlayback | null>(null)

  // Load (or drop) the source.
  useEffect(() => {
    const el = ref.current
    if (!load || !el) { setStatus('idle'); setPlayback(null); playbackRef.current = null; return }
    let detach: (() => void) | undefined
    let cancelled = false
    setStatus('loading')
    const fail = () => {
      if (cancelled) return
      // A link that has run out is renewed once, quietly.
      const current = playbackRef.current
      if (current && Date.parse(current.expiresAt) <= Date.now() && !quietRetry.current) {
        quietRetry.current = true
        setAttempt((a) => a + 1)
      } else setStatus('failed')
    }
    videoFeedApi.playback(video.videoId)
      .then(async (p) => {
        if (cancelled) return
        setPlayback(p)
        playbackRef.current = p
        detach = await attachHls(el, p.playlistUrl, fail)
        if (cancelled) detach()
        else setStatus('ready')
      })
      .catch(() => { if (!cancelled) setStatus('failed') })
    el.addEventListener('error', fail)
    return () => { cancelled = true; el.removeEventListener('error', fail); detach?.() }
  }, [load, video.videoId, attempt])

  // Play the active one, pause the rest.
  useEffect(() => {
    const el = ref.current
    if (!el) return
    if (!active) { el.pause(); setUserPaused(false); setUserStarted(false); return }
    if (status !== 'ready' || userPaused || (!autoplayAllowed() && !userStarted)) { el.pause(); return }
    el.muted = !unmuted
    el.play()?.catch(() => setPaused(true))
  }, [active, status, userPaused, userStarted, unmuted])

  // Sound follows the feed-wide choice.
  useEffect(() => { if (ref.current) ref.current.muted = !unmuted }, [unmuted])

  // Captions on or off.
  useEffect(() => {
    const tracks = ref.current?.textTracks
    if (!tracks) return
    for (let i = 0; i < tracks.length; i++) tracks[i].mode = captionsOn ? 'showing' : 'hidden'
  }, [captionsOn, playback])

  function togglePlay() {
    if (paused) { setUserPaused(false); setUserStarted(true) }
    else setUserPaused(true)
  }

  function tryAgain() {
    quietRetry.current = false
    setAttempt((a) => a + 1)
  }

  const captions = video.hasCaptions && (playback?.captions.length ?? 0) > 0
  return (
    <div className="feed-player">
      <video
        ref={ref}
        className="feed-video"
        poster={video.thumbnailUrl ?? undefined}
        playsInline
        loop
        muted={!unmuted}
        preload={load ? 'auto' : 'none'}
        onPlay={() => { setPaused(false); onPlayingChange?.(true) }}
        onPause={() => { setPaused(true); onPlayingChange?.(false) }}
        aria-hidden="true"
      >
        {playback?.captions.map((t) => <track key={t.language} kind="captions" srcLang={t.language} label={t.label} src={t.url} />)}
      </video>

      {status === 'failed' ? (
        <div className="feed-player-error" role="alert">
          <p>{FEED_TEXT.playbackFailed}</p>
          <button type="button" className="btn btn-primary" onClick={tryAgain}>{FEED_TEXT.tryAgain}</button>
        </div>
      ) : (
        <button type="button" className="feed-player-tap" onClick={togglePlay} disabled={status !== 'ready'}
          aria-label={paused ? FEED_TEXT.play(video.title) : FEED_TEXT.pause(video.title)}>
          {paused && status === 'ready' && <span className="feed-player-play" aria-hidden="true">▶</span>}
        </button>
      )}

      <div className="feed-player-controls">
        <button type="button" className="feed-icon-button" onClick={() => setFeedUnmuted(!unmuted)}
          aria-label={unmuted ? FEED_TEXT.mute : FEED_TEXT.unmute}>
          <span aria-hidden="true">{unmuted ? '🔊' : '🔇'}</span>
        </button>
        {captions && (
          <button type="button" className="feed-icon-button" aria-pressed={captionsOn} onClick={() => setCaptionsOn((c) => !c)}
            aria-label={FEED_TEXT.captions}>
            <span aria-hidden="true">CC</span>
          </button>
        )}
      </div>
    </div>
  )
}
