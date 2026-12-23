import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { postApi } from '../api/postApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_HOUSE_RULES, STUB_SLEEP_ID, stubPostApi, stubReports } from '@village/client/api/stubPostApi'
import { ApiError } from '@village/client/api/types'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

const POTTY = '7e57c0de-0000-4000-8000-000000000003'
const feed = () => screen.getByRole('region', { name: 'Posts' })
const cards = () => within(feed()).queryAllByRole('article')
const authors = () => cards().map((a) => within(a).getByRole('heading', { level: 3 }).textContent)

async function openSleep(member = true) {
  await signInDemo()
  if (member) await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
  const app = renderApp(`/communities/${STUB_SLEEP_ID}`)
  await screen.findByRole('heading', { level: 1, name: 'Sleep' })
  if (member) await within(feed()).findAllByRole('article')
  return app
}

// Dana (the demo Parent) writes a post in Sleep before the page opens.
async function danaPosts(body: string) {
  await signInDemo()
  await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
  await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
  return stubPostApi.createPost(STUB_SLEEP_ID, { body })
}

const menuFor = (card: HTMLElement) => within(card).getByRole('button', { name: /^More actions for/ })

describe('Post Feed', () => {
  it('invites non-members to join instead of showing posts, and shows them once joined', async () => {
    const { user } = await openSleep(false)

    expect(within(feed()).getByRole('heading', { name: 'Join to see posts' })).toBeInTheDocument()
    expect(cards()).toHaveLength(0)

    await user.click(within(feed()).getByRole('button', { name: 'Join Sleep' }))

    expect(await within(feed()).findAllByRole('article')).toHaveLength(20)
    expect(screen.getByRole('button', { name: 'Leave' })).toBeInTheDocument()
    expect(screen.getByText('You joined Sleep.')).toBeInTheDocument()
  })

  it('shows each post with its author display name, when, Edited, the text and its counts', async () => {
    await openSleep()

    expect(cards()).toHaveLength(20)
    expect(authors().slice(0, 3)).toEqual(['Sam', 'Priya', 'Jordan'])
    const edited = cards()[2]
    expect(edited).toHaveTextContent('Edited')
    expect(edited).toHaveTextContent('White noise has been a lifesaver for us. (3)')
    expect(edited).toHaveTextContent('6 likes')
    expect(edited).toHaveTextContent('4 comments')
    expect(edited.querySelector('time')).toHaveAttribute('dateTime', '2026-12-08T18:00:00.000Z')
    expect(cards()[0]).not.toHaveTextContent('Edited')
    expect(document.body.textContent).not.toMatch(/@|stub-author/)
  })

  it('keeps text as plain text, line breaks included', async () => {
    await danaPosts('<b>bold?</b> line one\nline two')
    renderApp(`/communities/${STUB_SLEEP_ID}`)

    const [mine] = await within(await screen.findByRole('region', { name: 'Posts' })).findAllByRole('article')
    const body = mine.querySelector('.post-body')!
    expect(body.textContent).toBe('bold? line one\nline two') // the stub strips tags, as the API does
    expect(body.querySelector('b')).toBeNull()
  })

  it('loads 20 more at a time and moves focus to the first new post', async () => {
    const { user } = await openSleep()

    await user.click(within(feed()).getByRole('button', { name: 'Load more posts' }))

    expect(await within(feed()).findByText(/\(21\)$/)).toBeInTheDocument()
    expect(cards()).toHaveLength(23)
    expect(document.activeElement).toBe(cards()[20])
    expect(within(feed()).queryByRole('button', { name: 'Load more posts' })).not.toBeInTheDocument()
  })

  it('says so when Load more fails, and can try again', async () => {
    const { user } = await openSleep()
    vi.spyOn(postApi, 'postFeed').mockRejectedValueOnce(new TypeError('offline'))

    await user.click(within(feed()).getByRole('button', { name: 'Load more posts' }))

    expect(await within(feed()).findByRole('alert')).toHaveTextContent("We couldn't load more posts.")
    expect(cards()).toHaveLength(20)
    await user.click(within(feed()).getByRole('button', { name: 'Load more posts' }))
    expect(await within(feed()).findByText(/\(21\)$/)).toBeInTheDocument()
  })

  it('has a friendly empty state', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(POTTY)
    renderApp(`/communities/${POTTY}`)

    expect(await screen.findByRole('heading', { name: 'No posts yet' })).toBeInTheDocument()
    expect(within(feed()).queryByRole('button', { name: 'Load more posts' })).not.toBeInTheDocument()
  })

  it('offers Try again when the feed does not load', async () => {
    vi.spyOn(postApi, 'postFeed').mockRejectedValueOnce(new TypeError('offline'))
    const { user } = await openSleep(false)
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    await user.click(within(feed()).getByRole('button', { name: 'Join Sleep' }))

    expect(await within(feed()).findByText(/We couldn't load the posts/)).toBeInTheDocument()
    await user.click(within(feed()).getByRole('button', { name: 'Try again' }))
    expect(await within(feed()).findAllByRole('article')).toHaveLength(20)
  })

  it('marks my post awaiting review, and only mine offer Edit and Delete', async () => {
    await danaPosts('Is anyone else just so tired?')
    vi.spyOn(postApi, 'postFeed') // real stub, but make the first post pending as the API would
      .mockImplementationOnce(async (id, cursor) => {
        const page = await stubPostApi.postFeed(id, cursor)
        return { ...page, items: page.items.map((p, i) => (i === 0 ? { ...p, isPending: true } : p)) }
      })
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)
    const [mine, other] = await within(await screen.findByRole('region', { name: 'Posts' })).findAllByRole('article')

    expect(mine).toHaveTextContent('Dana')
    expect(mine).toHaveTextContent('Awaiting review')
    expect(other).not.toHaveTextContent('Awaiting review')

    await user.click(menuFor(mine))
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Edit post', 'Delete post'])
    await user.keyboard('{Escape}')
    expect(screen.queryByRole('menu')).not.toBeInTheDocument()
    expect(document.activeElement).toBe(menuFor(mine))

    await user.click(menuFor(other))
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Report post', 'Block Sam'])
  })

  it('deletes my post after asking', async () => {
    await danaPosts('Delete me')
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)
    const [mine] = await within(await screen.findByRole('region', { name: 'Posts' })).findAllByRole('article')

    await user.click(menuFor(mine))
    await user.click(screen.getByRole('menuitem', { name: 'Delete post' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Delete this post?' })
    expect(document.activeElement).toBe(within(dialog).getByRole('button', { name: 'Cancel' }))
    await user.click(within(dialog).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByText('Your post was deleted.')).toBeInTheDocument()
    expect(within(feed()).queryByText('Delete me')).not.toBeInTheDocument()
    expect((await stubPostApi.postFeed(STUB_SLEEP_ID)).items.map((p) => p.body)).not.toContain('Delete me')
  })

  it('keeps the post and explains when deleting fails', async () => {
    await danaPosts('Keep me')
    vi.spyOn(postApi, 'deletePost').mockRejectedValue(new ApiError(404, 'PostNotFound'))
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)
    const [mine] = await within(await screen.findByRole('region', { name: 'Posts' })).findAllByRole('article')

    await user.click(menuFor(mine))
    await user.click(screen.getByRole('menuitem', { name: 'Delete post' }))
    await user.click(screen.getByRole('button', { name: 'Delete' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't delete your post. This post isn't available any more.")
    expect(within(feed()).getByText('Keep me')).toBeInTheDocument()
  })

  it('reports a post with a reason and an optional note', async () => {
    const { user } = await openSleep()

    await user.click(menuFor(cards()[1]))
    await user.click(screen.getByRole('menuitem', { name: 'Report post' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Report this post?' })
    const send = within(dialog).getByRole('button', { name: 'Send report' })
    expect(send).toBeDisabled()

    await user.click(within(dialog).getByRole('radio', { name: 'Spam or advertising' }))
    await user.type(within(dialog).getByLabelText(/Anything else/), 'Selling sleep courses')
    await user.click(send)

    expect(await screen.findByText('Thank you for telling us. A moderator will look at this post.')).toBeInTheDocument()
    expect(stubReports()).toEqual([expect.objectContaining({
      target: 'post', id: 'stub-post-sleep-01', reason: 'spam', note: 'Selling sleep courses' })])
  })

  it('offers "Puts a child at risk" as a report reason', async () => {
    const { user } = await openSleep()

    await user.click(menuFor(cards()[1]))
    await user.click(screen.getByRole('menuitem', { name: 'Report post' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Report this post?' })
    await user.click(within(dialog).getByRole('radio', { name: 'Puts a child at risk' }))
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))

    expect(await screen.findByText('Thank you for telling us. A moderator will look at this post.')).toBeInTheDocument()
    expect(stubReports()).toEqual([expect.objectContaining({ reason: 'child_safety' })])
  })

  it('blocks an author after asking, and their posts disappear', async () => {
    const { user } = await openSleep()
    expect(authors()).toContain('Sam')

    await user.click(menuFor(cards()[0]))
    await user.click(screen.getByRole('menuitem', { name: 'Block Sam' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Block Sam?' })
    expect(dialog).toHaveTextContent("You won't see each other's posts or comments")
    await user.click(within(dialog).getByRole('button', { name: 'Block' }))

    expect(await screen.findByText('You blocked Sam.')).toBeInTheDocument()
    await within(feed()).findAllByRole('article')
    expect(authors()).not.toContain('Sam')
    expect(authors()[0]).toBe('Priya')
  })
})
