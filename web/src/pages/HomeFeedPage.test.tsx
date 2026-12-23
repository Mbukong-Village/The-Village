import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { signInDemo } from '../test/family'
import { stubSetRoles } from '@village/client/api/stubAuthApi'
import { DEMO, renderApp } from '../test/renderApp'

describe('Home: the full-screen video feed', () => {
  it('is the home page for Parents, with Family and Communities a tap away', async () => {
    await signInDemo()
    const { user, router } = renderApp('/home')

    expect(await screen.findByRole('heading', { level: 1, name: 'Videos from your communities' })).toBeInTheDocument()
    const nav = screen.getByRole('navigation', { name: 'Main' })
    expect(within(nav).getByRole('link', { name: 'Home' })).toHaveAttribute('aria-current', 'page')
    expect(within(nav).getByRole('link', { name: 'Communities' })).toHaveAttribute('href', '/communities')

    await user.click(within(nav).getByRole('link', { name: 'Family' }))
    expect(router.state.location.pathname).toBe('/dashboard')
  })

  it("doesn't show the site header: the feed has its own bar", async () => {
    await signInDemo()
    renderApp('/home')
    await screen.findByRole('heading', { name: 'Videos from your communities' })
    expect(screen.getAllByRole('navigation', { name: 'Main' })).toHaveLength(1)
    expect(document.querySelector('.site-header')).toBeNull()
  })

  it('sends people without the Parent role to Communities', async () => {
    stubSetRoles(DEMO.email, ['Moderator'])
    await signInDemo()
    const { router } = renderApp('/home')
    await screen.findByRole('heading', { level: 1, name: 'Communities' })
    expect(router.state.location.pathname).toBe('/communities')
  })

  it('keeps the family dashboard at /dashboard, linked from the site header too', async () => {
    await signInDemo()
    const { user, router } = renderApp('/communities')
    const nav = await screen.findByRole('navigation', { name: 'Main' })
    await user.click(within(nav).getByRole('link', { name: 'Family' }))
    expect(router.state.location.pathname).toBe('/dashboard')
    expect(await screen.findByRole('heading', { level: 1, name: /^Good (morning|afternoon|evening)/ })).toBeInTheDocument()
  })
})
