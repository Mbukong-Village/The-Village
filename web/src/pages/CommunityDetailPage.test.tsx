import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { communityApi } from '../api/communityApi'
import { STUB_ARCHIVED_ID, monthlyCommunityId, stubCommunityApi } from '../api/stubCommunityApi'
import { ApiError } from '../api/types'
import { addChild, signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

const SLEEP = '7e57c0de-0000-4000-8000-000000000001'
const MONTH_7 = monthlyCommunityId('month-7')
const NOTE = 'You are added automatically as your child grows. If you leave, we will not add you again.'
const members = () => Number(/(\d+) members?/.exec(document.querySelector('.member-count')!.textContent!)![1])

describe('Community Detail', () => {
  it('shows a topic: name, description, type, age tags, member count and Join, but no members', async () => {
    await signInDemo()
    renderApp(`/communities/${SLEEP}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Sleep' })).toBeInTheDocument()
    expect(screen.getByText('Topic community')).toBeInTheDocument()
    expect(screen.getByText(/Naps, night waking/)).toBeInTheDocument()
    expect(within(screen.getByRole('list', { name: 'Age ranges' })).getAllByRole('listitem').map((li) => li.textContent))
      .toEqual(['Expecting', '0–11 months', '12–35 months', '3–5 years'])
    expect(members()).toBeGreaterThan(0)
    expect(screen.getByRole('button', { name: 'Join' })).toBeInTheDocument()
    expect(screen.queryByText(NOTE)).not.toBeInTheDocument()
    expect(document.body.textContent).not.toMatch(/demo@village\.test|Dana/)
  })

  it('has a clearly marked empty panel for Sprint 4 posts', async () => {
    await signInDemo()
    renderApp(`/communities/${SLEEP}`)

    const posts = await screen.findByRole('region', { name: 'Posts' })
    expect(posts).toHaveTextContent('Coming in Sprint 4')
    expect(within(posts).queryByRole('listitem')).not.toBeInTheDocument()
  })

  it('joins at once and counts the new member', async () => {
    await signInDemo()
    const { user } = renderApp(`/communities/${SLEEP}`)
    await screen.findByRole('heading', { level: 1, name: 'Sleep' })
    const before = members()

    await user.click(screen.getByRole('button', { name: 'Join' }))

    expect(screen.getByRole('button', { name: 'Leave' })).toBeInTheDocument()
    expect(members()).toBe(before + 1)
    expect(await screen.findByText('You joined Sleep.')).toBeInTheDocument()
  })

  it('asks before leaving, and puts things back with a message if leaving fails', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(SLEEP)
    let fail!: (e: unknown) => void
    vi.spyOn(communityApi, 'leaveCommunity').mockReturnValue(new Promise((_, reject) => { fail = reject }))
    const { user } = renderApp(`/communities/${SLEEP}`)
    await screen.findByRole('heading', { level: 1, name: 'Sleep' })
    const before = members()

    await user.click(screen.getByRole('button', { name: 'Leave' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Leave Sleep?' })
    await user.click(within(dialog).getByRole('button', { name: 'Leave' }))
    expect(screen.getByRole('button', { name: 'Join' })).toBeInTheDocument() // straight away
    expect(members()).toBe(before - 1)
    fail(new TypeError('Failed to fetch'))

    expect(await screen.findByRole('button', { name: 'Leave' })).toBeInTheDocument()
    expect(members()).toBe(before)
    expect(screen.getByRole('alert')).toHaveTextContent("We couldn't leave Sleep.")
  })

  it('explains Monthly communities, and leaving one offers Rejoin', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    const { user } = renderApp(`/communities/${MONTH_7}`)

    expect(await screen.findByRole('heading', { level: 1, name: 'Month 7' })).toBeInTheDocument()
    expect(screen.getByText('Monthly community')).toBeInTheDocument()
    expect(screen.getByText('For parents of children aged 7 months')).toBeInTheDocument()
    expect(screen.getByText(NOTE)).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Leave' }))
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Leave' }))

    expect(await screen.findByText('You left Month 7.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Rejoin' })).toBeInTheDocument()
  })

  it('has no Join button for a month that is not the child’s', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    renderApp(`/communities/${monthlyCommunityId('month-8')}`)

    expect(await screen.findByText('For parents of children aged 8 months')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Join|Rejoin|Leave/ })).not.toBeInTheDocument()
  })

  it.each([['archived', STUB_ARCHIVED_ID], ['unknown', 'no-such-community']])(
    'shows a friendly message for an %s community', async (_, id) => {
      await signInDemo()
      const { user, router } = renderApp(`/communities/${id}`)

      expect(await screen.findByRole('heading', { name: "This community isn't available" })).toBeInTheDocument()
      await user.click(screen.getByRole('link', { name: 'Discover communities' }))
      expect(router.state.location.search).toBe('?tab=discover')
    })

  it('offers Try again when loading fails for another reason', async () => {
    await signInDemo()
    vi.spyOn(communityApi, 'getCommunity').mockRejectedValueOnce(new ApiError(500, 'server_error'))
    const { user } = renderApp(`/communities/${SLEEP}`)

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't load this community.")
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Sleep' })).toBeInTheDocument()
  })

  it('opens from a card name in Discover and My communities', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(SLEEP)
    const { user, router } = renderApp('/communities')

    await user.click(within(await screen.findByRole('list', { name: 'My communities' })).getByRole('link', { name: 'Sleep' }))

    expect(router.state.location.pathname).toBe(`/communities/${SLEEP}`)
    expect(await screen.findByRole('heading', { level: 1, name: 'Sleep' })).toBeInTheDocument()
    await user.click(screen.getByRole('link', { name: '← Communities' }))
    expect(router.state.location.pathname).toBe('/communities')
  })
})
