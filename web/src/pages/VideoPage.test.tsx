import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { stubAddOwnVideo, stubResetVideoFeedControls, stubVideoFeedControls, stubVideoReports } from '@village/client/api/stubVideoFeedApi'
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

beforeEach(async () => {
  stubResetVideoFeedControls()
  vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => {})
  await signInDemo()
})
afterEach(() => vi.restoreAllMocks())

// Plays the page's video to the given second.
function playTo(seconds: number) {
  const video = document.querySelector('video')!
  Object.defineProperty(video, 'currentTime', { value: seconds, configurable: true })
  fireEvent.timeUpdate(video)
}

describe('A video\'s page (/videos/:id)', () => {
  it('shows a member the video with its details, and counts a view after 3 seconds of playing', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    renderApp('/videos/stub-video-sleep-2')

    expect(await screen.findByRole('heading', { level: 1, name: 'Sleep tip 2' })).toBeInTheDocument()
    expect(screen.getByLabelText('Sleep tip 2', { selector: 'video' })).toHaveAttribute('controls')
    expect(screen.getByRole('link', { name: 'Sleep' })).toHaveAttribute('href', `/communities/${SLEEP}`)
    const meta = screen.getByText(/^by Priya/)
    expect(meta).toHaveTextContent('0:55')
    expect(meta).toHaveTextContent('0 views')

    playTo(2)
    await new Promise((r) => setTimeout(r, 50))
    expect(meta).toHaveTextContent('0 views')
    playTo(3.2)
    await waitFor(() => expect(meta).toHaveTextContent('1 view'))
    playTo(6)
    await new Promise((r) => setTimeout(r, 50))
    expect(meta).toHaveTextContent('1 view')
  })

  it('likes, shares the in-app link, and reports', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/videos/stub-video-sleep-3')
    await screen.findByRole('heading', { level: 1, name: 'Sleep tip 3' })
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })

    await user.click(screen.getByRole('button', { name: 'Like "Sleep tip 3" (0 likes)' }))
    expect(await screen.findByRole('button', { name: 'Unlike "Sleep tip 3" (1 like)' })).toHaveAttribute('aria-pressed', 'true')

    stubVideoFeedControls.failNextLike = true
    await user.click(screen.getByRole('button', { name: 'Unlike "Sleep tip 3" (1 like)' }))
    expect(await screen.findByText("We couldn't save your like. Try again.")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Unlike "Sleep tip 3" (1 like)' })).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Share "Sleep tip 3"' }))
    expect(writeText).toHaveBeenCalledWith(`${window.location.origin}/videos/stub-video-sleep-3`)
    expect(await screen.findByText('Link copied. Only members of Sleep can watch it.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Report' }))
    const dialog = await screen.findByRole('alertdialog', { name: 'Report this video?' })
    await user.click(within(dialog).getByLabelText('Spam or advertising'))
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(await screen.findByText('Thanks. A moderator will check it against the house rules.')).toBeInTheDocument()
    expect(stubVideoReports()).toEqual([expect.objectContaining({ videoId: 'stub-video-sleep-3', reason: 'spam' })])
  })

  it('shows the comments below and adds one', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
    const { user } = renderApp('/videos/stub-video-sleep-1')
    const comments = await screen.findByRole('region', { name: 'Comments (0)' })
    expect(await within(comments).findByText('No comments yet. Be the first.')).toBeInTheDocument()

    await user.type(within(comments).getByLabelText('Write a comment'), 'So useful, thank you')
    await user.click(within(comments).getByRole('button', { name: 'Comment' }))
    expect(await within(comments).findByText('So useful, thank you')).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 2, name: 'Comments (1)' })).toBeInTheDocument()
  })

  it('asks a non-member only to join, then shows the video in place', async () => {
    const { user } = renderApp('/videos/stub-video-feeding-2')

    expect(await screen.findByRole('heading', { level: 1, name: 'Join Feeding and Nutrition to watch' })).toBeInTheDocument()
    expect(screen.queryByText(/First foods/)).not.toBeInTheDocument()
    expect(document.querySelector('video')).toBeNull()

    await user.click(screen.getByRole('button', { name: 'Join Feeding and Nutrition' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'First foods 2' })).toBeInTheDocument()
    expect((await stubCommunityApi.myCommunities()).map((c) => c.id)).toContain(FEEDING)
  })

  it('says a missing or hidden video isn\'t available', async () => {
    renderApp('/videos/stub-video-archived-1')
    expect(await screen.findByRole('heading', { level: 1, name: "This video isn't available." })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to your videos' })).toHaveAttribute('href', '/home')
  })

  it('lets the uploader edit their video, asking first about personal details', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const id = stubAddOwnVideo('My bedtime routine', SLEEP)
    const { user } = renderApp(`/videos/${id}`)
    await screen.findByRole('heading', { level: 1, name: 'My bedtime routine' })
    expect(screen.queryByRole('button', { name: 'Report' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Edit' }))
    const title = screen.getByLabelText('Title')
    await user.clear(title)
    await user.click(screen.getByRole('button', { name: 'Save changes' }))
    expect(await screen.findByText('Give your video a title.')).toBeInTheDocument()

    await user.type(title, 'Bedtime in five steps')
    await user.type(screen.getByLabelText('Description (optional)'), 'Text me on 07700 900123')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))
    const ask = await screen.findByRole('alertdialog', { name: 'Save anyway?' })
    await user.click(within(ask).getByRole('button', { name: 'Go back and edit' }))
    await user.clear(screen.getByLabelText('Description (optional)'))
    await user.type(screen.getByLabelText('Description (optional)'), 'What worked for us.')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Bedtime in five steps' })).toBeInTheDocument()
    expect(screen.getByText('What worked for us.')).toBeInTheDocument()
    expect(screen.getByText('Your changes were saved.')).toBeInTheDocument()
  })

  it('lets the uploader delete their video after asking, then goes to the community', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    const id = stubAddOwnVideo('Delete me', SLEEP)
    const { user } = renderApp(`/videos/${id}`)
    await screen.findByRole('heading', { level: 1, name: 'Delete me' })

    await user.click(screen.getByRole('button', { name: 'Delete' }))
    const confirm = await screen.findByRole('alertdialog', { name: 'Delete this video?' })
    expect(confirm).toHaveTextContent("This can't be undone.")
    await user.click(within(confirm).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Sleep' })).toBeInTheDocument()
    renderApp(`/videos/${id}`)
    expect(await screen.findAllByRole('heading', { level: 1, name: "This video isn't available." })).not.toHaveLength(0)
  })
})
