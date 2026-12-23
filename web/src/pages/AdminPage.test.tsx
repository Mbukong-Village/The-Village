import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'
import { signInDemoAs } from '../test/staff'

describe('Admin (/admin)', () => {
  it('is only for Admins', async () => {
    await signInDemoAs('Moderator')
    renderApp('/admin')

    expect(await screen.findByText('This page is for Admins.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
  })

  it('publishes as Community Team at once; members see it with the Team badge and no Block', async () => {
    await signInDemoAs('Admin')
    const { user, router } = renderApp('/admin')
    expect(await screen.findByRole('link', { name: 'Admin' })).toHaveAttribute('href', '/admin')

    await user.selectOptions(await screen.findByLabelText('Community'), 'Sleep')
    await user.type(screen.getByLabelText('Post'), 'Welcome, everyone!')
    await user.click(screen.getByRole('button', { name: 'Publish as Community Team' }))

    const done = await screen.findByRole('status')
    expect(done).toHaveTextContent('Published in Sleep.')
    expect(screen.getByLabelText('Post')).toHaveValue('')
    await user.click(within(done).getByRole('link', { name: 'View the post' }))
    expect(router.state.location.pathname).toMatch(new RegExp(`^/communities/${STUB_SLEEP_ID}/posts/`))

    // A member's view.
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const [team] = (await stubPostApi.postFeed(STUB_SLEEP_ID)).items
    expect(team).toMatchObject({ isTeam: true, isPending: false, author: { displayName: 'Community Team' } })
    await expect(stubPostApi.blockAuthor(team.id)).rejects.toMatchObject({ title: 'CannotBlockTeam' })
  })

  it('asks for a community and some text before publishing', async () => {
    await signInDemoAs('Admin')
    const { user } = renderApp('/admin')

    await user.click(await screen.findByRole('button', { name: 'Publish as Community Team' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Choose a community first.')

    await user.selectOptions(screen.getByLabelText('Community'), 'Sleep')
    await user.click(screen.getByRole('button', { name: 'Publish as Community Team' }))
    expect(screen.getByRole('alert')).toHaveTextContent('Write something first.')
  })

  it('has no Admin or Review links for Parents', async () => {
    await signInDemo()
    renderApp('/home')
    expect(await screen.findByRole('link', { name: 'Communities' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Review' })).not.toBeInTheDocument()
  })
})
