import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { postApi } from '../api/postApi'
import { stubResentCount } from '@village/client/api/stubAuthApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_HOUSE_RULES, STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import { ApiError } from '@village/client/api/types'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

const POTTY = '7e57c0de-0000-4000-8000-000000000003'
const feed = () => screen.getByRole('region', { name: 'Posts' })
const box = () => screen.getByLabelText('Write a post')
const postButton = () => screen.getByRole('button', { name: 'Post' })
const cards = () => within(feed()).queryAllByRole('article')

// Edits the stub's stored user (before the app loads it), e.g. to unverify or suspend them.
function editMe(change: (me: Record<string, unknown>) => void) {
  const db = JSON.parse(localStorage.getItem('village.stub-db')!)
  change(db.users[db.sessionEmail].me)
  localStorage.setItem('village.stub-db', JSON.stringify(db))
}

// Dana, a member of Potty Training (empty to start), on its page.
async function openPotty({ agreed = true } = {}) {
  await signInDemo()
  await stubCommunityApi.joinCommunity(POTTY)
  if (agreed) await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
  const app = renderApp(`/communities/${POTTY}`)
  await screen.findByRole('heading', { name: 'No posts yet' })
  return app
}

describe('Post composer', () => {
  it('asks for the house rules once, then posts to the top of the feed', async () => {
    const { user } = await openPotty({ agreed: false })

    await user.type(box(), 'Any tips for night training?')
    expect(screen.getByText('28 of 2,000 characters')).toBeInTheDocument()
    await user.click(postButton())

    const rules = await screen.findByRole('alertdialog', { name: 'House rules' })
    expect(rules).toHaveTextContent('1. Be kind.')
    await user.click(within(rules).getByRole('button', { name: 'I agree' }))

    expect(await screen.findByText('Your post is up in Potty Training.')).toBeInTheDocument()
    expect(cards()).toHaveLength(1)
    expect(cards()[0]).toHaveTextContent('Dana')
    expect(cards()[0]).toHaveTextContent('Any tips for night training?')
    expect(box()).toHaveValue('')
    expect((await stubPostApi.houseRules()).acceptedByMe).toBe(true)

    await user.type(box(), 'And a second one')
    await user.click(postButton())
    await waitFor(() => expect(cards()).toHaveLength(2))
    expect(cards()[0]).toHaveTextContent('And a second one') // newest first
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('keeps the text when the house rules are put off', async () => {
    const { user } = await openPotty({ agreed: false })
    await user.type(box(), 'Not yet')
    await user.click(postButton())
    await user.click(await screen.findByRole('button', { name: 'Not now' }))

    expect(box()).toHaveValue('Not yet')
    expect(cards()).toHaveLength(0)
  })

  it('counts characters as the API does and refuses more than 2000 without sending', async () => {
    const { user } = await openPotty()
    const create = vi.spyOn(postApi, 'createPost')

    await user.click(box())
    await user.paste(`${'a'.repeat(1999)}<b>😀</b>b`) // tags don't count; the emoji counts once
    expect(screen.getByText('1 character too many')).toBeInTheDocument()
    expect(box()).toHaveAttribute('aria-invalid', 'true')
    await user.click(postButton())

    expect(screen.getByText("That's too long. Shorten it and try again.")).toBeInTheDocument()
    expect(document.activeElement).toBe(box())
    expect(create).not.toHaveBeenCalled()

    await user.keyboard('{Backspace}')
    expect(screen.getByText('2,000 of 2,000 characters')).toBeInTheDocument()
  })

  it('asks for something to post', async () => {
    const { user } = await openPotty()
    await user.type(box(), '   ')
    await user.click(postButton())
    expect(screen.getByText('Write something first.')).toBeInTheDocument()
  })

  it('checks before sharing personal details, and can go back to edit', async () => {
    const { user } = await openPotty()
    await user.type(box(), 'Call me on 07700 900123')
    await user.click(postButton())

    let dialog = await screen.findByRole('alertdialog', { name: 'Share personal details?' })
    expect(dialog).toHaveTextContent('It looks like your post includes a phone number.')
    expect(document.activeElement).toBe(within(dialog).getByRole('button', { name: 'Go back and edit' }))
    await user.click(within(dialog).getByRole('button', { name: 'Go back and edit' }))
    expect(box()).toHaveValue('Call me on 07700 900123')
    expect(cards()).toHaveLength(0)

    await user.click(postButton())
    dialog = await screen.findByRole('alertdialog', { name: 'Share personal details?' })
    await user.click(within(dialog).getByRole('button', { name: 'Post anyway' }))
    expect(await screen.findByText('Your post is up in Potty Training.')).toBeInTheDocument()
    expect(cards()).toHaveLength(1)
    expect(cards()[0]).toHaveTextContent('Call me on 07700 900123')
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('tells the writer when a post waits for review, and marks it', async () => {
    const { user } = await openPotty()
    await user.type(box(), 'Some days I feel like I want to end it all')
    await user.click(postButton())

    expect(await screen.findByText(/Your post is waiting for a moderator to check it. Until then, only you can see it./))
      .toBeInTheDocument()
    expect(cards()[0]).toHaveTextContent('Awaiting review')
  })

  it('keeps refused text so it can be changed', async () => {
    const { user } = await openPotty()
    await user.type(box(), 'Crypto giveaway for parents')
    await user.click(postButton())

    expect(await screen.findByText("This can't be posted because it breaks the house rules. Change it and try again."))
      .toBeInTheDocument()
    expect(box()).toHaveValue('Crypto giveaway for parents')
    expect(cards()).toHaveLength(0)
  })

  it('says when posting opens again after the hourly limit', async () => {
    const { user } = await openPotty()
    vi.spyOn(postApi, 'createPost').mockRejectedValue(new ApiError(429, 'RateLimited', undefined, {}, { retryAfterSeconds: 700 }))
    await user.type(box(), 'One more')
    await user.click(postButton())

    expect(await screen.findByRole('alert')).toHaveTextContent(
      "We couldn't post that. You've posted a lot in the last hour. You can post again in about 12 minutes.")
    expect(box()).toHaveValue('One more')
  })

  it('shows a verify-email banner instead of the composer, with a new link on request', async () => {
    await signInDemo()
    editMe((me) => { me.emailVerified = false })
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)
    await within(await screen.findByRole('region', { name: 'Posts' })).findAllByRole('article')

    expect(within(feed()).getByText('Verify your email address to post.')).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a post')).not.toBeInTheDocument()
    const before = stubResentCount()
    await user.click(screen.getByRole('button', { name: 'Send me a new link' }))

    expect(await screen.findByText("We've sent a new link. Check your inbox.")).toBeInTheDocument()
    expect(stubResentCount()).toBe(before + 1)
  })

  it('shows the composer to an unverified member when the API does not require verification', async () => {
    await signInDemo()
    const { authApi } = await import('../api/authApi')
    const me = (await authApi.getMe())!
    vi.spyOn(authApi, 'getMe').mockResolvedValue({ ...me, emailVerified: false, mustVerifyEmail: false })
    await stubCommunityApi.joinCommunity(POTTY)
    await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
    renderApp(`/communities/${POTTY}`)

    expect(await screen.findByLabelText('Write a post')).toBeInTheDocument()
    expect(screen.queryByText('Verify your email address to post.')).not.toBeInTheDocument()
  })

  it('tells suspended members they cannot post', async () => {
    await signInDemo()
    editMe((me) => { me.status = 'suspended' })
    await stubCommunityApi.joinCommunity(POTTY)
    renderApp(`/communities/${POTTY}`)

    expect(await screen.findByText(/Your account is suspended, so you can't post or comment right now./)).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a post')).not.toBeInTheDocument()
  })

  it('edits my own post in place and marks it Edited', async () => {
    const { user } = await openPotty()
    await user.type(box(), 'First try')
    await user.click(postButton())
    const [mine] = await within(feed()).findAllByRole('article')
    expect(mine).not.toHaveTextContent('Edited')

    await user.click(within(mine).getByRole('button', { name: /More actions/ }))
    await user.click(screen.getByRole('menuitem', { name: 'Edit post' }))
    const editBox = screen.getByLabelText('Edit your post')
    expect(editBox).toHaveValue('First try')
    await user.click(screen.getByRole('button', { name: 'Cancel' }))
    expect(within(feed()).getByText('First try')).toBeInTheDocument()

    await user.click(within(cards()[0]).getByRole('button', { name: /More actions/ }))
    await user.click(screen.getByRole('menuitem', { name: 'Edit post' }))
    await user.clear(screen.getByLabelText('Edit your post'))
    await user.type(screen.getByLabelText('Edit your post'), 'Second try')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Your post was updated.')).toBeInTheDocument()
    expect(cards()[0]).toHaveTextContent('Second try')
    expect(cards()[0]).toHaveTextContent('Edited')
    expect(document.activeElement).toBe(cards()[0])
    expect((await stubPostApi.postFeed(POTTY)).items[0].body).toBe('Second try')
  })
})
