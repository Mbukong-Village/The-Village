import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { stubResetVideoFeedControls, stubVideoFeedControls, stubVideoReports } from '@village/client/api/stubVideoFeedApi'
import { STUB_HOUSE_RULES, stubPostApi } from '@village/client/api/stubPostApi'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

vi.mock('hls.js', () => {
  class FakeHls {
    static isSupported = () => true
    static Events = { ERROR: 'hlsError' }
    on() {}
    loadSource() {}
    attachMedia() {}
    destroy() {}
  }
  return { default: FakeHls }
})

const topic = (n: number) => `7e57c0de-0000-4000-8000-${String(n).padStart(12, '0')}`
const SLEEP = topic(1)
const FEEDING = topic(2)
const WORK = topic(4)

beforeEach(async () => {
  sessionStorage.clear()
  stubResetVideoFeedControls()
  vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(function (this: HTMLMediaElement) { this.dispatchEvent(new Event('play')); return Promise.resolve() })
  vi.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(function (this: HTMLMediaElement) { this.dispatchEvent(new Event('pause')) })
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {})
  window.matchMedia = vi.fn().mockImplementation((q: string) => ({ matches: false, media: q, addEventListener() {}, removeEventListener() {} }))
  await signInDemo()
})
afterEach(() => vi.restoreAllMocks())

const region = (n: number, title: string, community: string) => screen.findByRole('region', { name: `Video ${n}: ${title}, from ${community}` })
const live = () => document.querySelector('[aria-live="polite"]')!

describe('The swipe feed on /home', () => {
  it('shows each video with its title, creator and community, newest first', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    renderApp('/home')

    const first = await region(1, 'Sleep tip 1', 'Sleep')
    expect(within(first).getByRole('heading', { level: 2, name: 'Sleep tip 1' })).toBeInTheDocument()
    expect(within(first).getByText('by Sam · Sleep')).toBeInTheDocument()
    expect(within(first).getByRole('button', { name: 'Like "Sleep tip 1" (0 likes)' })).toBeInTheDocument()
    expect(within(first).getByRole('button', { name: 'Comments on "Sleep tip 1" (0)' })).toBeInTheDocument()
    expect(live()).toHaveTextContent('Video 1: Sleep tip 1, from Sleep')
  })

  it('moves with Next and Previous, and with the arrow keys, announcing each video', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/home')
    await region(1, 'Sleep tip 1', 'Sleep')
    expect(screen.getByRole('button', { name: 'Previous video' })).toBeDisabled()

    await user.click(screen.getByRole('button', { name: 'Next video' }))
    expect(live()).toHaveTextContent('Video 2: Sleep tip 2, from Sleep')
    await user.keyboard('{ArrowDown}')
    expect(live()).toHaveTextContent('Video 3: Sleep tip 3, from Sleep')
    await user.keyboard('{ArrowUp}')
    expect(live()).toHaveTextContent('Video 2: Sleep tip 2, from Sleep')
    await user.click(screen.getByRole('button', { name: 'Previous video' }))
    expect(live()).toHaveTextContent('Video 1: Sleep tip 1, from Sleep')
  })

  it('likes at once, and keeps the like', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/home')
    const first = await region(1, 'Sleep tip 1', 'Sleep')

    await user.click(within(first).getByRole('button', { name: 'Like "Sleep tip 1" (0 likes)' }))
    expect(within(first).getByRole('button', { name: 'Unlike "Sleep tip 1" (1 like)' })).toHaveAttribute('aria-pressed', 'true')
    await user.click(within(first).getByRole('button', { name: 'Unlike "Sleep tip 1" (1 like)' }))
    expect(await within(first).findByRole('button', { name: 'Like "Sleep tip 1" (0 likes)' })).toBeInTheDocument()
  })

  it('puts a like back, with a message, when it can not be saved', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/home')
    const first = await region(1, 'Sleep tip 1', 'Sleep')
    stubVideoFeedControls.failNextLike = true

    await user.click(within(first).getByRole('button', { name: 'Like "Sleep tip 1" (0 likes)' }))
    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't save your like. Try again.")
    expect(within(first).getByRole('button', { name: 'Like "Sleep tip 1" (0 likes)' })).toHaveAttribute('aria-pressed', 'false')
  })

  it('says when the feed can not load, and tries again', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    stubVideoFeedControls.failNextFeed = true
    const { user } = renderApp('/home')

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't load your videos.")
    await user.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await region(1, 'Sleep tip 1', 'Sleep')).toBeInTheDocument()
  })

  it('loads more as the end comes near, then says you are all caught up', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    await stubCommunityApi.joinCommunity(WORK)
    const { user } = renderApp('/home')
    await screen.findAllByRole('region', { name: /^Video \d+:/ })

    for (let i = 0; i < 12; i++) await user.click(screen.getByRole('button', { name: 'Next video' }))
    await waitFor(() => expect(screen.getAllByRole('region', { name: /^Video \d+:/ })).toHaveLength(13))
    expect(await screen.findByRole('region', { name: "You're all caught up" })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Your communities' })).toHaveAttribute('href', '/communities')
  })

  it('asks people who joined nothing to join a community', async () => {
    renderApp('/home')
    const end = await screen.findByRole('region', { name: 'Join a community to see videos' })
    expect(within(end).getByRole('link', { name: 'Discover communities' })).toHaveAttribute('href', '/communities?tab=discover')
  })

  it('gives a source only to the current and the next video', async () => {
    await stubCommunityApi.joinCommunity(FEEDING)
    renderApp('/home')
    await region(1, 'First foods 1', 'Feeding and Nutrition')
    const videos = () => [...document.querySelectorAll('video')].map((v) => v.getAttribute('preload'))
    await waitFor(() => expect(videos()).toEqual(['auto', 'auto', 'none', 'none', 'none', 'none']))
  })

  describe('actions on a video', () => {
    beforeEach(async () => { await stubCommunityApi.joinCommunity(SLEEP) })

    const openMenu = async (user: ReturnType<typeof renderApp>['user'], title: string) => {
      const r = await screen.findByRole('region', { name: new RegExp(`^Video \\d+: ${title},`) })
      await user.click(within(r).getByRole('button', { name: `More actions for "${title}"` }))
      return r
    }

    it('opens the comments, adds one, and closes with Escape back to the Comments button', async () => {
      await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
      const { user } = renderApp('/home')
      const first = await region(1, 'Sleep tip 1', 'Sleep')
      const button = within(first).getByRole('button', { name: 'Comments on "Sleep tip 1" (0)' })

      await user.click(button)
      const panel = await screen.findByRole('dialog', { name: 'Comments on "Sleep tip 1"' })
      expect(await within(panel).findByText('No comments yet. Be the first.')).toBeInTheDocument()
      await user.type(within(panel).getByLabelText('Write a comment'), 'Thank you, this helped')
      await user.click(within(panel).getByRole('button', { name: 'Comment' }))
      expect(await within(panel).findByText('Thank you, this helped')).toBeInTheDocument()
      expect(within(first).getByRole('button', { name: 'Comments on "Sleep tip 1" (1)' })).toBeInTheDocument()

      await user.keyboard('{Escape}')
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
      expect(within(first).getByRole('button', { name: 'Comments on "Sleep tip 1" (1)' })).toHaveFocus()
    })

    it('closes the comments with Escape even when focus has left the panel', async () => {
      const { user } = renderApp('/home')
      const first = await region(1, 'Sleep tip 1', 'Sleep')
      await user.click(within(first).getByRole('button', { name: 'Comments on "Sleep tip 1" (0)' }))
      await screen.findByRole('dialog', { name: 'Comments on "Sleep tip 1"' })

      // As when the Comment button is disabled while sending: the browser drops focus to the page.
      ;(document.activeElement as HTMLElement | null)?.blur()
      expect(document.activeElement).toBe(document.body)
      await user.keyboard('{Escape}')
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    })

    it('copies the in-app link when sharing, and says who can watch it', async () => {
      const { user } = renderApp('/home')
      // After renderApp: user-event puts in its own clipboard when it's set up.
      const writeText = vi.fn().mockResolvedValue(undefined)
      Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
      const first = await region(1, 'Sleep tip 1', 'Sleep')

      await user.click(within(first).getByRole('button', { name: 'Share "Sleep tip 1"' }))
      expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/videos/stub-video-sleep-1`)
      expect(await screen.findByRole('status')).toHaveTextContent('Link copied. Only members of Sleep can watch it.')
    })

    it('reports a video with a reason', async () => {
      const { user } = renderApp('/home')
      await openMenu(user, 'Sleep tip 1')
      await user.click(screen.getByRole('menuitem', { name: 'Report' }))
      const dialog = await screen.findByRole('alertdialog', { name: 'Report this video?' })
      await user.click(within(dialog).getByLabelText('Puts a child at risk'))
      await user.click(within(dialog).getByRole('button', { name: 'Send report' }))

      expect(await screen.findByText('Thanks. A moderator will check it against the house rules.')).toBeInTheDocument()
      expect(stubVideoReports()).toEqual([expect.objectContaining({ videoId: 'stub-video-sleep-1', reason: 'child_safety' })])
    })

    it('blocks the creator after asking, and their videos leave the feed at once', async () => {
      const { user } = renderApp('/home')
      await openMenu(user, 'Sleep tip 1')
      await user.click(screen.getByRole('menuitem', { name: 'Block Sam' }))
      const dialog = await screen.findByRole('alertdialog', { name: 'Block Sam?' })
      await user.click(within(dialog).getByRole('button', { name: 'Block' }))

      expect(await screen.findByText('You blocked Sam.')).toBeInTheDocument()
      expect(screen.queryByText(/by Sam ·/)).not.toBeInTheDocument()
      expect(await region(1, 'Sleep tip 2', 'Sleep')).toBeInTheDocument()
    })

    it('hides a video for good with Not interested, and Undo puts it back', async () => {
      const { user } = renderApp('/home')
      await openMenu(user, 'Sleep tip 1')
      await user.click(screen.getByRole('menuitem', { name: 'Not interested' }))

      expect(await screen.findByText("Hidden. You won't see this video again.")).toBeInTheDocument()
      expect(screen.queryByRole('heading', { name: 'Sleep tip 1' })).not.toBeInTheDocument()
      await user.click(screen.getByRole('button', { name: 'Undo' }))
      expect(await region(1, 'Sleep tip 1', 'Sleep')).toBeInTheDocument()
    })
  })
})

describe('Take a break', () => {
  const MIN = 60_000
  let now = Date.UTC(2026, 11, 1, 9)
  beforeEach(() => { now = Date.UTC(2026, 11, 1, 9); vi.spyOn(Date, 'now').mockImplementation(() => now) })

  it('pauses after 20 minutes of watching and offers Keep watching or Go to Family', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/home')
    await region(1, 'Sleep tip 1', 'Sleep')
    await waitFor(() => expect(HTMLMediaElement.prototype.play).toHaveBeenCalled())
    const pause = vi.mocked(HTMLMediaElement.prototype.pause)
    pause.mockClear()

    now += 19 * MIN
    await new Promise((r) => setTimeout(r, 1200))
    expect(screen.queryByRole('dialog', { name: 'Take a break?' })).not.toBeInTheDocument()

    now += 2 * MIN
    const card = await screen.findByRole('dialog', { name: 'Take a break?' }, { timeout: 2000 })
    expect(pause).toHaveBeenCalled()
    expect(within(card).getByRole('button', { name: 'Keep watching' })).toHaveFocus()
    expect(within(card).getByRole('link', { name: 'Go to Family' })).toHaveAttribute('href', '/dashboard')

    await user.keyboard('{ArrowDown}')
    expect(live()).toHaveTextContent('Video 1: Sleep tip 1, from Sleep')

    await user.click(within(card).getByRole('button', { name: 'Keep watching' }))
    expect(screen.queryByRole('dialog', { name: 'Take a break?' })).not.toBeInTheDocument()
  })

  it('never interrupts when the reminder is switched off in Settings', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/settings')
    const reminder = await screen.findByRole('switch', { name: 'Take a break reminders' })
    expect(reminder).toBeChecked()
    await user.click(reminder)
    await waitFor(() => expect(reminder).not.toBeChecked())

    await user.click(screen.getByRole('link', { name: 'Home' }))
    await region(1, 'Sleep tip 1', 'Sleep')
    await waitFor(() => expect(HTMLMediaElement.prototype.play).toHaveBeenCalled())
    now += 30 * MIN
    await new Promise((r) => setTimeout(r, 1500))
    expect(screen.queryByRole('dialog', { name: 'Take a break?' })).not.toBeInTheDocument()
  })
})
