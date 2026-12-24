import { describe, expect, it } from 'vitest'
import { BREAK_AFTER_MS, IDLE_RESET_MS, breakDue, keepWatching, onPlay, onStop, played, startBreakTimer } from './breakTimer'

const MIN = 60_000

describe('the take-a-break timer', () => {
  it('counts only playing time, across pauses', () => {
    let s = onPlay(startBreakTimer(), 0)
    s = onStop(s, 15 * MIN)
    s = onPlay(s, 20 * MIN)            // a 5-minute pause doesn't count
    expect(played(s, 24 * MIN)).toBe(19 * MIN)
    expect(breakDue(s, 24 * MIN)).toBe(false)
    expect(breakDue(s, 25 * MIN)).toBe(true)
  })

  it('starts again after 10 minutes with nothing playing', () => {
    let s = onStop(onPlay(startBreakTimer(), 0), 19 * MIN)
    s = onPlay(s, 19 * MIN + IDLE_RESET_MS)
    expect(played(s, 19 * MIN + IDLE_RESET_MS + MIN)).toBe(MIN)
  })

  it('keeps the count after a shorter pause', () => {
    let s = onStop(onPlay(startBreakTimer(), 0), 19 * MIN)
    s = onPlay(s, 19 * MIN + IDLE_RESET_MS - 1)
    expect(breakDue(s, 19 * MIN + IDLE_RESET_MS - 1 + MIN)).toBe(true)
  })

  it('starts again after Keep watching', () => {
    let s = onPlay(startBreakTimer(), 0)
    expect(breakDue(s, BREAK_AFTER_MS)).toBe(true)
    s = keepWatching(s, BREAK_AFTER_MS)
    expect(played(s, BREAK_AFTER_MS + MIN)).toBe(MIN)
  })

  it('ignores a repeated play or stop', () => {
    const s = onPlay(startBreakTimer(), 0)
    expect(onPlay(s, 5 * MIN)).toBe(s)
    const t = onStop(s, MIN)
    expect(onStop(t, 2 * MIN)).toBe(t)
  })
})
