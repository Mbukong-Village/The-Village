import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { stubResetVideoFeedControls, stubVideoFeedApi, stubVideoFeedControls } from '@village/client/api/stubVideoFeedApi'
import type { FeedVideo } from '@village/client/api/types'
import { videoFeedApi } from '../api/videoFeedApi'
import { signInDemo } from '../test/family'
import { FeedPlayer } from './FeedPlayer'

// A stand-in for hls.js that records how it was set up.
const hlsInstances: { config: Record<string, unknown>; source?: string; media?: HTMLVideoElement; destroyed: boolean }[] = []
vi.mock('hls.js', () => {
  class FakeHls {
    static isSupported = () => true
    static Events = { ERROR: 'hlsError' }
    record: (typeof hlsInstances)[number]
    constructor(config: Record<string, unknown>) { this.record = { config, destroyed: false }; hlsInstances.push(this.record) }
    on() {}
    loadSource(url: string) { this.record.source = url }
    attachMedia(media: HTMLVideoElement) { this.record.media = media }
    destroy() { this.record.destroyed = true }
  }
  return { default: FakeHls }
})

const SLEEP = '7e57c0de-0000-4000-8000-000000000001'
let canPlayHls = ''
let reducedMotion = false
const play = vi.fn(function (this: HTMLMediaElement) { this.dispatchEvent(new Event('play')); return Promise.resolve() })
const pause = vi.fn(function (this: HTMLMediaElement) { this.dispatchEvent(new Event('pause')) })

beforeEach(async () => {
  sessionStorage.clear()
  stubResetVideoFeedControls()
  hlsInstances.length = 0
  canPlayHls = ''
  reducedMotion = false
  play.mockClear()
  pause.mockClear()
  vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(play)
  vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(pause)
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {})
  vi.spyOn(HTMLMediaElement.prototype, 'canPlayType').mockImplementation(() => canPlayHls as CanPlayTypeResult)
  window.matchMedia = vi.fn().mockImplementation((q: string) => ({ matches: reducedMotion && q.includes('reduce'), media: q, addEventListener() {}, removeEventListener() {} }))
  await signInDemo()
  await stubCommunityApi.joinCommunity(SLEEP)
})
afterEach(() => vi.restoreAllMocks())

async function video(id: string): Promise<FeedVideo> {
  const page = await stubVideoFeedApi.feed()
  const found = page.items.find((v) => v.videoId === id)
  if (!found) throw new Error(`no ${id}`)
  return { ...found, thumbnailUrl: `https://cdn.test/${id}.jpg` }
}
const videoEl = () => document.querySelector('video')!

describe('FeedPlayer', () => {
  it('holds nothing but its thumbnail until the feed asks it to load', async () => {
    const spy = vi.spyOn(videoFeedApi, 'playback')
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active={false} load={false} />)
    expect(videoEl()).toHaveAttribute('poster', 'https://cdn.test/stub-video-sleep-1.jpg')
    expect(videoEl()).not.toHaveAttribute('src')
    expect(videoEl()).toHaveAttribute('preload', 'none')
    expect(spy).not.toHaveBeenCalled()
  })

  it('lets a phone browser play the HLS link itself, without hls.js', async () => {
    canPlayHls = 'maybe'
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active={false} load />)
    await waitFor(() => expect(videoEl().getAttribute('src')).toBe('/stub-videos/stub-video-sleep-1.m3u8'))
    expect(hlsInstances).toHaveLength(0)
  })

  it('uses hls.js elsewhere, starting at the lowest quality', async () => {
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active={false} load />)
    await waitFor(() => expect(hlsInstances).toHaveLength(1))
    expect(hlsInstances[0]).toMatchObject({ source: '/stub-videos/stub-video-sleep-1.m3u8', media: videoEl() })
    expect(hlsInstances[0].config).toMatchObject({ startLevel: 0, capLevelToPlayerSize: true })
  })

  it('plays muted when active, pauses when not, and a tap pauses or plays', async () => {
    const v = await video('stub-video-sleep-1')
    const user = userEvent.setup()
    const { rerender } = render(<FeedPlayer video={v} active load />)
    await waitFor(() => expect(play).toHaveBeenCalled())
    expect(videoEl().muted).toBe(true)

    await user.click(screen.getByRole('button', { name: 'Pause "Sleep tip 1"' }))
    expect(pause).toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: 'Play "Sleep tip 1"' }))
    expect(play).toHaveBeenCalledTimes(2)

    pause.mockClear()
    rerender(<FeedPlayer video={v} active={false} load />)
    expect(pause).toHaveBeenCalled()
  })

  it('remembers unmuting for the rest of the session', async () => {
    const user = userEvent.setup()
    const { unmount } = render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    await user.click(screen.getByRole('button', { name: 'Unmute' }))
    expect(videoEl().muted).toBe(false)
    expect(screen.getByRole('button', { name: 'Mute' })).toBeInTheDocument()
    unmount()

    render(<FeedPlayer video={await video('stub-video-sleep-2')} active load />)
    await waitFor(() => expect(play).toHaveBeenCalled())
    expect(videoEl().muted).toBe(false)
    expect(sessionStorage.getItem('village.feed-unmuted')).toBe('1')
  })

  it('waits for Play when the person asked for less motion', async () => {
    reducedMotion = true
    const user = userEvent.setup()
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    const playButton = await screen.findByRole('button', { name: 'Play "Sleep tip 1"' })
    await waitFor(() => expect(playButton).toBeEnabled())
    expect(play).not.toHaveBeenCalled()
    await user.click(playButton)
    expect(play).toHaveBeenCalled()
  })

  it('offers captions only when the video has them', async () => {
    const user = userEvent.setup()
    const { unmount } = render(<FeedPlayer video={await video('stub-video-sleep-2')} active load />)
    await waitFor(() => expect(play).toHaveBeenCalled())
    expect(screen.queryByRole('button', { name: 'Captions' })).not.toBeInTheDocument()
    unmount()

    render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    const cc = await screen.findByRole('button', { name: 'Captions' })
    expect(cc).toHaveAttribute('aria-pressed', 'false')
    expect(document.querySelector('track')).toHaveAttribute('srclang', 'en')
    await user.click(cc)
    expect(cc).toHaveAttribute('aria-pressed', 'true')
  })

  it('says when a video can’t play, and Try again asks for a new link', async () => {
    stubVideoFeedControls.failPlayback = new Set(['stub-video-sleep-1'])
    const user = userEvent.setup()
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    expect(await screen.findByRole('alert')).toHaveTextContent("This video couldn't play.")

    stubVideoFeedControls.failPlayback = undefined
    await user.click(screen.getByRole('button', { name: 'Try again' }))
    await waitFor(() => expect(screen.queryByRole('alert')).not.toBeInTheDocument())
    await waitFor(() => expect(play).toHaveBeenCalled())
  })

  it('shows the message when the video itself fails to play', async () => {
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    await waitFor(() => expect(play).toHaveBeenCalled())
    act(() => { videoEl().dispatchEvent(new Event('error')) })
    expect(await screen.findByRole('alert')).toHaveTextContent("This video couldn't play.")
  })

  it('renews an expired link once, without a message', async () => {
    const real = stubVideoFeedApi.playback
    const spy = vi.spyOn(videoFeedApi, 'playback')
      .mockImplementationOnce(async (id) => ({ ...(await real(id)), expiresAt: new Date(Date.now() - 1000).toISOString() }))
    render(<FeedPlayer video={await video('stub-video-sleep-1')} active load />)
    await waitFor(() => expect(play).toHaveBeenCalled())
    act(() => { videoEl().dispatchEvent(new Event('error')) })
    await waitFor(() => expect(spy).toHaveBeenCalledTimes(2))
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})
