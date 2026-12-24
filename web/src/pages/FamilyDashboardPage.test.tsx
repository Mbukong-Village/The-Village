import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { familyApi } from '../api/familyApi'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { addChild, signInDemo } from '../test/family'
import { DEMO, greetingFor, renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

describe('Family Dashboard', () => {
  it('greets the parent and shows their profile', async () => {
    await signInDemo()
    renderApp('/dashboard')

    expect(await screen.findByRole('heading', { level: 1, name: greetingFor(DEMO.displayName) })).toBeInTheDocument()
    const profile = screen.getByRole('region', { name: 'Your profile' })
    expect(profile).toHaveTextContent(DEMO.email)
    expect(within(profile).getByRole('link', { name: 'Edit profile' })).toHaveAttribute('href', '/profile-setup')
  })

  it('invites a parent with no children to add the first one', async () => {
    await signInDemo()
    const { user, router } = renderApp('/dashboard')

    await user.click(await screen.findByRole('link', { name: 'Add your first child' }))

    expect(router.state.location.pathname).toBe('/children/new')
  })

  it('shows one card per child with age, range, stage and its milestone', async () => {
    await signInDemo()
    const { id } = await addChild('Toddler', 20)
    await addChild('Baby', -2)
    renderApp('/dashboard')

    const toddler = (await screen.findByRole('heading', { name: 'Toddler', level: 3 })).closest('li')!
    expect(toddler).toHaveTextContent('1 year 8 months')
    expect(within(toddler).getByText('12–35 months', { selector: '.badge' })).toBeInTheDocument()
    expect(within(toddler).getByRole('heading', { name: '12–35 months', level: 4 })).toBeInTheDocument()
    const milestones = within(toddler).getByRole('list', { name: 'Milestones for 12–35 months' })
    expect(milestones.children).toHaveLength(1)
    expect(milestones).toHaveTextContent('Walking and first words')
    expect(within(toddler).getByRole('link', { name: 'Edit Toddler' })).toHaveAttribute('href', `/children/${id}`)
    // Oldest first, expected babies last.
    const cards = within(screen.getByRole('list', { name: 'Your children' }))
    expect(cards.getAllByRole('heading', { level: 3 }).map((h) => h.textContent)).toEqual(['Toddler', 'Baby'])
    expect(screen.getByRole('link', { name: 'Add child' })).toHaveAttribute('href', '/children/new')
  })

  it("lists the parent's groups with a note for this month's move", async () => {
    await signInDemo()
    await addChild('Seven', 7)
    renderApp('/dashboard')

    const groups = await screen.findByRole('region', { name: 'Your groups' })
    expect(await within(groups).findByText('Month 7')).toBeInTheDocument()
    expect(within(groups).getByText('You moved to Month 7 this month')).toBeInTheDocument()
  })

  it.each([['Seven', 7, 'Month 7'], ['Bump', -2, 'Expecting'], ['Four', 50, '3–5 years']])(
    'opens the Community Detail page from a group (%s)', async (nickname, months, group) => {
      await signInDemo()
      await addChild(nickname, months)
      const { user } = renderApp('/dashboard')

      const groups = await screen.findByRole('region', { name: 'Your groups' })
      await user.click(await within(groups).findByRole('link', { name: new RegExp(`^${group}`) }))

      expect(await screen.findByRole('heading', { level: 1, name: group })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Leave' })).toBeInTheDocument()
    })

  it('shows skeletons while loading instead of a blank screen', async () => {
    await signInDemo()
    vi.spyOn(familyApi, 'getDashboard').mockReturnValue(new Promise(() => {}))
    vi.spyOn(familyApi, 'getGroups').mockReturnValue(new Promise(() => {}))
    renderApp('/dashboard')

    expect(await screen.findByText('Loading your family…')).toBeInTheDocument()
    expect(screen.getByText('Loading your groups…')).toBeInTheDocument()
  })

  it('offers Try again when the family fails to load, and groups fail on their own', async () => {
    await signInDemo()
    await addChild('Bean', 3)
    vi.spyOn(familyApi, 'getDashboard').mockRejectedValueOnce(new TypeError('Failed to fetch'))
    vi.spyOn(familyApi, 'getGroups').mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = renderApp('/dashboard')

    const family = await screen.findByRole('region', { name: 'Your family' })
    expect(await within(family).findByRole('alert')).toHaveTextContent("We couldn't load your family")
    const groups = screen.getByRole('region', { name: 'Your groups' })
    expect(await within(groups).findByRole('alert')).toHaveTextContent("We couldn't load your groups")

    await user.click(within(family).getByRole('button', { name: 'Try again' }))
    expect(await screen.findByRole('heading', { name: 'Bean', level: 3 })).toBeInTheDocument()
    expect(within(groups).getByRole('alert')).toBeInTheDocument() // still failed until its own retry
  })

  it('explains to non-Parents that family profiles are for parents', async () => {
    await stubAuthApi.register({ email: 'mo@village.test', password: 'Str0ng!pass', dateOfBirth: '1985-01-01', role: 'Mentor' })
    await stubAuthApi.login('mo@village.test', 'Str0ng!pass')
    await stubAuthApi.updateProfile({ firstName: 'Mo', lastName: 'M', displayName: 'Mo' })
    const getDashboard = vi.spyOn(familyApi, 'getDashboard')
    renderApp('/dashboard')

    expect(await screen.findByRole('heading', { name: 'Family profiles are for parents' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Your groups' })).not.toBeInTheDocument()
    expect(getDashboard).not.toHaveBeenCalled()
  })
})
