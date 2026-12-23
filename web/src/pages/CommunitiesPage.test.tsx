import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { communityApi } from '../api/communityApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { ApiError } from '@village/client/api/types'
import { addChild, signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

const SLEEP = '7e57c0de-0000-4000-8000-000000000001'

afterEach(() => vi.restoreAllMocks())

const myList = () => screen.findByRole('list', { name: 'My communities' })
const cardNames = (list: HTMLElement) => within(list).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)

describe('Communities area', () => {
  it('is in the main navigation once signed in', async () => {
    await signInDemo()
    const { user, router } = renderApp('/home')

    const nav = await screen.findByRole('navigation', { name: 'Main' })
    await user.click(within(nav).getByRole('link', { name: 'Communities' }))

    expect(router.state.location.pathname).toBe('/communities')
    expect(await screen.findByRole('heading', { level: 1, name: 'Communities' })).toBeInTheDocument()
    // The site header's nav (the feed's own bar has gone with the feed).
    expect(within(await screen.findByRole('navigation', { name: 'Main' })).getByRole('link', { name: 'Communities' })).toHaveAttribute('aria-current', 'page')
  })

  it('opens on My communities, and the tabs work with the keyboard', async () => {
    await signInDemo()
    const { user, router } = renderApp('/communities')

    const mine = await screen.findByRole('tab', { name: 'My communities' })
    expect(mine).toHaveAttribute('aria-selected', 'true')
    mine.focus()
    await user.keyboard('{ArrowRight}')

    const discover = screen.getByRole('tab', { name: 'Discover' })
    expect(discover).toHaveAttribute('aria-selected', 'true')
    expect(discover).toHaveFocus()
    expect(router.state.location.search).toBe('?tab=discover')
    expect(screen.getByRole('tabpanel')).toHaveAttribute('aria-labelledby', 'tab-discover')
  })

  it('shows a friendly empty state that leads to Discover', async () => {
    await signInDemo()
    const { user } = renderApp('/communities')

    expect(await screen.findByRole('heading', { name: 'No communities yet' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Discover communities' }))

    expect(screen.getByRole('tab', { name: 'Discover' })).toHaveAttribute('aria-selected', 'true')
  })

  it('lists Monthly communities first with a small label, then topics with their age tags and counts', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    await stubCommunityApi.joinCommunity(SLEEP)
    renderApp('/communities')

    const list = await myList()
    expect(cardNames(list)).toEqual(['Month 7', 'Sleep'])
    const [month, sleep] = within(list).getAllByRole('listitem').filter((li) => li.classList.contains('community-card'))
    expect(within(month).getByText('Monthly')).toBeInTheDocument()
    expect(within(sleep).queryByText('Monthly')).not.toBeInTheDocument()
    expect(within(within(sleep).getByRole('list', { name: 'Age ranges' })).getAllByRole('listitem').map((t) => t.textContent))
      .toEqual(['Expecting', '0–11 months', '12–35 months', '3–5 years'])
    expect(sleep).toHaveTextContent(/\d+ members/)
    expect(sleep).not.toHaveTextContent('[object')
  })

  it('asks before leaving, then removes the community at once', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user } = renderApp('/communities')

    await user.click(within(await myList()).getByRole('button', { name: 'Leave Sleep' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Leave Sleep?' })
    expect(dialog).toHaveTextContent('You can join again at any time.')
    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Leave Sleep' }))
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Leave' }))

    expect(screen.queryByRole('heading', { name: 'Sleep' })).not.toBeInTheDocument()
    expect(await screen.findByRole('status')).toHaveTextContent('You left Sleep.')
    expect((await stubCommunityApi.getCommunity(SLEEP)).isMember).toBe(false)
  })

  it('explains that leaving a Monthly community is for good, unless you rejoin', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    const { user } = renderApp('/communities')

    await user.click(within(await myList()).getByRole('button', { name: 'Leave Month 7' }))

    expect(screen.getByRole('alertdialog')).toHaveTextContent('If you leave, we will not add you to Month 7 again.')
  })

  it('puts the community back with a message when leaving fails', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(SLEEP)
    let fail!: (e: unknown) => void
    vi.spyOn(communityApi, 'leaveCommunity').mockReturnValue(new Promise((_, reject) => { fail = reject }))
    const { user } = renderApp('/communities')

    await user.click(within(await myList()).getByRole('button', { name: 'Leave Sleep' }))
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Leave' }))
    expect(screen.queryByRole('heading', { name: 'Sleep' })).not.toBeInTheDocument() // gone straight away
    fail(new TypeError('Failed to fetch'))

    expect(await screen.findByRole('heading', { name: 'Sleep' })).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent("We couldn't leave Sleep.")
  })

  it('shows loading, then an error with Try again', async () => {
    await signInDemo()
    let fail!: (e: unknown) => void
    const spy = vi.spyOn(communityApi, 'myCommunities')
      .mockReturnValueOnce(new Promise((_, reject) => { fail = reject }))
    const { user } = renderApp('/communities')

    expect(await screen.findByText('Loading your communities…')).toBeInTheDocument()
    fail(new ApiError(500, 'server_error'))
    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't load your communities.")
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    await waitFor(() => expect(spy).toHaveBeenCalledTimes(2))
    expect(await screen.findByRole('heading', { name: 'No communities yet' })).toBeInTheDocument()
  })
})
