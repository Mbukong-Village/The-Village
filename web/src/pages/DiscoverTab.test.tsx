import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { communityApi } from '../api/communityApi'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { monthlyCommunityId, stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { addChild, signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

const DISCOVER = '/communities?tab=discover'
const results = () => screen.findByRole('list', { name: 'All communities' })
const names = (list: HTMLElement) => within(list).getAllByRole('heading', { level: 3 }).map((h) => h.textContent)
const card = (list: HTMLElement, name: string) => within(list).getByRole('heading', { name, level: 3 }).closest('li')!

// Signs in as a new Mentor or Specialist with a finished profile, approved (role granted) or not.
async function signInAs(role: 'Mentor' | 'Specialist', approved: boolean) {
  const email = `${role.toLowerCase()}-${crypto.randomUUID()}@village.test`
  await stubAuthApi.register({ email, password: 'Str0ng!pass', dateOfBirth: '1980-01-01', role })
  const db = JSON.parse(localStorage.getItem('village.stub-db')!)
  db.users[email].me.profileComplete = true
  if (approved) db.users[email].me.roles = [role]
  localStorage.setItem('village.stub-db', JSON.stringify(db))
  await stubAuthApi.login(email, 'Str0ng!pass')
}

describe('Discover', () => {
  it('lists every community by name, 20 a page: my month is joined, other months say who they are for', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    const { user } = renderApp(DISCOVER)

    const list = await results()
    expect(within(list).getAllByRole('heading', { level: 3 })).toHaveLength(20)
    expect(screen.getByText('49 communities')).toBeInTheDocument()
    expect(screen.getByText('Page 1 of 3')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled()
    expect(card(list, 'Month 7')).toHaveTextContent('Joined')
    expect(card(list, 'Month 8')).toHaveTextContent('For parents of children aged 8 months')
    expect(within(card(list, 'Month 8')).queryByRole('button')).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Next' }))
    expect(await screen.findByText('Page 2 of 3')).toBeInTheDocument()
    expect(names(await results())[0]).toBe('Month 13')
  })

  it('searches half a second after typing stops, ignoring case', async () => {
    await signInDemo()
    const browse = vi.spyOn(communityApi, 'browseCommunities')
    const { user } = renderApp(DISCOVER)
    await results()

    await user.type(screen.getByLabelText('Search communities'), 'SLE')
    expect(browse).not.toHaveBeenCalledWith(expect.objectContaining({ q: 'SLE' })) // still waiting

    await waitFor(() => expect(names(screen.getByRole('list', { name: 'All communities' }))).toEqual(['Sleep']), { timeout: 2000 })
    expect(browse.mock.calls.filter(([q]) => q.q === 'SLE')).toHaveLength(1)
  })

  it('asks for two letters before searching', async () => {
    await signInDemo()
    const { user } = renderApp(DISCOVER)
    await results()

    await user.type(screen.getByLabelText('Search communities'), 'S')

    expect(screen.getByText('Type at least 2 letters to search.')).toBeInTheDocument()
  })

  it('filters by type and age range', async () => {
    await signInDemo()
    const { user } = renderApp(DISCOVER)
    await results()

    await user.selectOptions(screen.getByLabelText('Type'), 'topic')
    await user.selectOptions(screen.getByLabelText('Age range'), '12-35m')

    // Tagged 12–35 months: Sleep, Feeding, Potty Training, Working Parents, Screen Time, Health, Self-care.
    await waitFor(() => expect(screen.getByText('7 communities')).toBeInTheDocument())
    const shown = names(await results())
    expect(shown).toContain('Potty Training')
    expect(shown).not.toContain('Starting School')
  })

  it('says when nothing matches, and Clear filters shows everything again', async () => {
    await signInDemo()
    const { user } = renderApp(`${DISCOVER}&q=nothing-like-this`)

    expect(await screen.findByRole('heading', { name: 'No communities match' })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Clear filters' }))

    expect(await screen.findByText('49 communities')).toBeInTheDocument()
    expect(screen.getByLabelText('Search communities')).toHaveValue('')
  })

  it('suggests topics for the children’s ages, and nothing without children', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    renderApp(DISCOVER)

    const row = await screen.findByRole('list', { name: 'Suggested for you' })
    expect(names(row).sort()).toEqual(['Feeding and Nutrition', 'Health and Wellbeing', 'Parent Self-care', 'Sleep', 'Working Parents'])
  })

  it('shows no suggestions row for a parent without children', async () => {
    await signInDemo()
    renderApp(DISCOVER)
    await results()

    await waitFor(() => expect(screen.queryByText('Loading suggestions…')).not.toBeInTheDocument())
    expect(screen.queryByRole('heading', { name: 'Suggested for you' })).not.toBeInTheDocument()
  })

  it('joins at once, counts the new member, and the community appears in My communities', async () => {
    await signInDemo()
    const { user } = renderApp(`${DISCOVER}&q=sleep`)
    const list = await results()
    const before = Number(/(\d+) members/.exec(card(list, 'Sleep').textContent!)![1])

    await user.click(within(list).getByRole('button', { name: 'Join Sleep' }))

    expect(card(list, 'Sleep')).toHaveTextContent('Joined')
    expect(card(list, 'Sleep')).toHaveTextContent(`${before + 1} members`)
    expect(await screen.findByText('You joined Sleep.')).toBeInTheDocument()
    await user.click(screen.getByRole('tab', { name: 'My communities' }))
    expect(names(await screen.findByRole('list', { name: 'My communities' }))).toEqual(['Sleep'])
  })

  it('undoes a join that fails, with a message', async () => {
    await signInDemo()
    let fail!: (e: unknown) => void
    vi.spyOn(communityApi, 'joinCommunity').mockReturnValue(new Promise((_, reject) => { fail = reject }))
    const { user } = renderApp(`${DISCOVER}&q=sleep`)
    const list = await results()

    await user.click(within(list).getByRole('button', { name: 'Join Sleep' }))
    expect(card(list, 'Sleep')).toHaveTextContent('Joined') // straight away
    fail(new TypeError('Failed to fetch'))

    expect(await within(list).findByRole('button', { name: 'Join Sleep' })).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent("We couldn't join Sleep. We couldn't reach The Village.")
  })

  it('offers Rejoin for the child’s month after leaving it', async () => {
    await signInDemo()
    await addChild('Bean', 7)
    await stubCommunityApi.leaveCommunity(monthlyCommunityId('month-7'))
    const { user } = renderApp(`${DISCOVER}&q=month 7`)

    await user.click(within(await results()).getByRole('button', { name: 'Rejoin Month 7' }))

    expect(await screen.findByText('You joined Month 7.')).toBeInTheDocument()
  })

  it('shows Mentors topics only, without the type filter or suggestions', async () => {
    await signInAs('Mentor', true)
    renderApp(DISCOVER)

    const list = await results()
    expect(screen.getByText('8 communities')).toBeInTheDocument()
    expect(names(list)).toContain('Sleep')
    expect(screen.queryByLabelText('Type')).not.toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Suggested for you' })).not.toBeInTheDocument()
  })

  it('explains to someone awaiting approval why communities are closed', async () => {
    await signInAs('Specialist', false)
    renderApp('/communities')

    expect(await screen.findByRole('heading', { name: 'Communities open once your account is approved' })).toBeInTheDocument()
    expect(screen.getByText(/checking your Specialist request/)).toBeInTheDocument()
  })
})
