// "Take a break?" (SPEC.md "The swipe feed (web)"): after 20 minutes of playing time the feed pauses and
// suggests a break. The count starts again after 10 minutes with nothing playing, or after Keep watching.
// Pure: the feed tells it when playing starts and stops; times are milliseconds (Date.now()).
export const BREAK_AFTER_MS = 20 * 60_000
export const IDLE_RESET_MS = 10 * 60_000

export interface BreakState {
  playedMs: number
  playingSince: number | null
  stoppedAt: number | null
}

export const startBreakTimer = (): BreakState => ({ playedMs: 0, playingSince: null, stoppedAt: null })

export function played(s: BreakState, now: number): number {
  return s.playedMs + (s.playingSince === null ? 0 : now - s.playingSince)
}

export function onPlay(s: BreakState, now: number): BreakState {
  if (s.playingSince !== null) return s
  const idle = s.stoppedAt !== null && now - s.stoppedAt >= IDLE_RESET_MS
  return { playedMs: idle ? 0 : s.playedMs, playingSince: now, stoppedAt: null }
}

export function onStop(s: BreakState, now: number): BreakState {
  if (s.playingSince === null) return s
  return { playedMs: s.playedMs + (now - s.playingSince), playingSince: null, stoppedAt: now }
}

export const breakDue = (s: BreakState, now: number) => played(s, now) >= BREAK_AFTER_MS

// Keep watching: the count starts again from now.
export const keepWatching = (s: BreakState, now: number): BreakState =>
  ({ playedMs: 0, playingSince: s.playingSince === null ? null : now, stoppedAt: s.stoppedAt })
