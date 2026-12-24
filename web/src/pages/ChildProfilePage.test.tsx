import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { familyApi } from '../api/familyApi'
import { addChild, pickDate, signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

beforeEach(signInDemo)
afterEach(() => vi.restoreAllMocks())

describe('Child Profile: adding', () => {
  it('adds a child and returns to the dashboard with a confirmation', async () => {
    const { user, router } = renderApp('/children/new')
    await user.type(await screen.findByLabelText('Nickname'), '  Bean  ')
    await pickDate(user, 4)
    await user.click(screen.getByRole('button', { name: 'Add child' }))

    expect(await screen.findByText('Added Bean to your family.')).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/dashboard')
    expect(await screen.findByRole('heading', { name: 'Bean', level: 3 })).toBeInTheDocument()
  })

  it('explains what is missing and focuses the first problem', async () => {
    const { user } = renderApp('/children/new')
    await user.click(await screen.findByRole('button', { name: 'Add child' }))

    expect(screen.getByText('Enter a nickname.')).toBeInTheDocument()
    expect(screen.getByText('Choose the birth month.')).toBeInTheDocument()
    expect(screen.getByLabelText('Nickname')).toHaveFocus()
    expect(screen.getByLabelText('Nickname')).toHaveAttribute('aria-invalid', 'true')
  })

  it('limits nicknames to 50 characters', async () => {
    const { user } = renderApp('/children/new')
    await user.type(await screen.findByLabelText('Nickname'), 'a'.repeat(51))
    await user.tab()

    expect(screen.getByText('Nickname must be 50 characters or fewer.')).toBeInTheDocument()
  })

  it('refuses a birth month in the future and points to the Expecting switch', async () => {
    // Pin the date to June, so later months of this year are in the future (impossible to pick in December).
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date(Date.UTC(2026, 5, 15, 12)))
    try {
      const { user } = renderApp('/children/new')
      await user.type(await screen.findByLabelText('Nickname'), 'Soon')
      await user.selectOptions(screen.getByLabelText('Birth month'), '9')
      await user.selectOptions(screen.getByLabelText('Birth year'), '2026')
      await user.click(screen.getByRole('button', { name: 'Add child' }))

      expect(screen.getByText(/can't be in the future/)).toBeInTheDocument()
    } finally {
      vi.useRealTimers()
    }
  })

  it('switches the pickers to a due date when expecting', async () => {
    const { user } = renderApp('/children/new')
    const toggle = await screen.findByRole('switch', { name: 'Expecting a baby' })
    expect(toggle).toHaveAttribute('aria-checked', 'false')

    await user.click(toggle)

    expect(toggle).toHaveAttribute('aria-checked', 'true')
    expect(screen.getByLabelText('Due month')).toBeInTheDocument()
    const years = within(screen.getByLabelText('Due year')).getAllByRole('option').slice(1).map((o) => o.textContent)
    const y = new Date().getUTCFullYear()
    expect(years).toEqual([String(y), String(y + 1)])
  })

  it('refuses a due date more than 9 months ahead, or this month', async () => {
    const { user } = renderApp('/children/new')
    await user.type(await screen.findByLabelText('Nickname'), 'Baby')
    await user.click(screen.getByRole('switch', { name: 'Expecting a baby' }))

    await pickDate(user, -10, 'Due')
    await user.click(screen.getByRole('button', { name: 'Add child' }))
    expect(screen.getByText('The due date must be within the next 9 months.')).toBeInTheDocument()

    await pickDate(user, 0, 'Due')
    expect(screen.getByText(/Switch off 'Expecting a baby'/)).toBeInTheDocument()
  })

  it('adds an expected baby', async () => {
    const { user } = renderApp('/children/new')
    await user.type(await screen.findByLabelText('Nickname'), 'Peanut')
    await user.click(screen.getByRole('switch', { name: 'Expecting a baby' }))
    await pickDate(user, -2, 'Due')
    await user.click(screen.getByRole('button', { name: 'Add child' }))

    const card = (await screen.findByRole('heading', { name: 'Peanut', level: 3 })).closest('li')!
    expect(within(card).getByText('Expecting', { selector: '.child-age' })).toBeInTheDocument()
  })

  it('says so when the family already has 10 children', async () => {
    for (let i = 0; i < 10; i++) await addChild(`Kid ${i}`, i)
    const { user } = renderApp('/children/new')
    await user.type(await screen.findByLabelText('Nickname'), 'Eleven')
    await pickDate(user, 3)
    await user.click(screen.getByRole('button', { name: 'Add child' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('You can add up to 10 children')
  })

  it('explains the privacy of the profile', async () => {
    renderApp('/children/new')
    const note = await screen.findByRole('complementary', { name: 'Privacy' })
    expect(note).toHaveTextContent('only a nickname and the month and year of birth')
    expect(note).toHaveTextContent('never a full name or exact date of birth')
  })
})

describe('Child Profile: editing and removing', () => {
  it('shows a skeleton, then the saved values, and saves changes', async () => {
    const { id } = await addChild('Bean', 5)
    let release!: () => void
    const original = familyApi.getChild
    vi.spyOn(familyApi, 'getChild').mockImplementationOnce((childId) =>
      new Promise((resolve) => { release = () => resolve(original(childId)) }))
    const { user } = renderApp(`/children/${id}`)

    expect(await screen.findByText('Loading the profile…')).toBeInTheDocument()
    release()
    expect(await screen.findByRole('heading', { name: 'Edit Bean' })).toBeInTheDocument()
    expect(screen.getByLabelText('Nickname')).toHaveValue('Bean')
    expect(screen.getByRole('switch')).toHaveAttribute('aria-checked', 'false')

    await user.clear(screen.getByLabelText('Nickname'))
    await user.type(screen.getByLabelText('Nickname'), 'Beanie')
    await user.click(screen.getByRole('button', { name: 'Save changes' }))

    expect(await screen.findByText("Saved Beanie's profile.")).toBeInTheDocument()
  })

  it('offers Try again when the profile fails to load', async () => {
    const { id } = await addChild('Bean', 5)
    vi.spyOn(familyApi, 'getChild').mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = renderApp(`/children/${id}`)

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't reach The Village")
    await user.click(screen.getByRole('button', { name: 'Try again' }))

    expect(await screen.findByRole('heading', { name: 'Edit Bean' })).toBeInTheDocument()
  })

  it('says when a profile no longer exists', async () => {
    renderApp('/children/no-such-child')
    expect(await screen.findByRole('heading', { name: 'Profile not found' })).toBeInTheDocument()
  })

  it('asks before removing, explains it is permanent, and Cancel or Escape keeps the child', async () => {
    const { id } = await addChild('Bean', 5)
    const { user } = renderApp(`/children/${id}`)
    const remove = await screen.findByRole('button', { name: 'Remove Bean' })

    await user.click(remove)
    const dialog = screen.getByRole('alertdialog', { name: 'Remove Bean?' })
    expect(dialog).toHaveTextContent('permanently')
    expect(within(dialog).getByRole('button', { name: 'Cancel' })).toHaveFocus()

    await user.keyboard('{Escape}')
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(remove).toHaveFocus()

    await user.click(remove)
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))
    expect(await familyApi.getChild(id)).toMatchObject({ nickname: 'Bean' })
  })

  it('removes the child after confirming', async () => {
    const { id } = await addChild('Bean', 5)
    const { user, router } = renderApp(`/children/${id}`)

    await user.click(await screen.findByRole('button', { name: 'Remove Bean' }))
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Remove permanently' }))

    expect(await screen.findByText("Removed Bean's profile.")).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/dashboard')
    await waitFor(async () => expect(await familyApi.listChildren()).toEqual([]))
  })
})
