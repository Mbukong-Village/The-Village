import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { stubFamilyApi as api } from '@village/client/api/stubFamilyApi'
import { ApiError } from '@village/client/api/types'

// The stub must follow the same rules as the real API, or page tests would pass against wrong behaviour.
describe('stubFamilyApi', () => {
  beforeEach(async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date(Date.UTC(2026, 5, 15, 12)))
    await stubAuthApi.login('demo@village.test', 'Demo!pass1')
  })
  afterEach(() => vi.useRealTimers())

  const err = (p: Promise<unknown>) => p.then(() => undefined, (e: unknown) => e as ApiError)

  it('adds a child with a trimmed nickname and a calculated age', async () => {
    const child = await api.addChild({ nickname: '  Bean ', birthYear: 2025, birthMonth: 3 })

    expect(child).toMatchObject({
      nickname: 'Bean', ageInMonths: 15, ageLabel: '1 year 3 months', isExpecting: false,
      ageRange: { key: '12-35m' }, journeyStage: { id: 3 },
    })
  })

  it('treats a future month as expecting', async () => {
    const child = await api.addChild({ nickname: 'Baby', birthYear: 2026, birthMonth: 9 })

    expect(child).toMatchObject({ isExpecting: true, ageInMonths: null, ageLabel: 'Expecting', ageRange: { key: 'expecting' } })
  })

  it('rejects the same input as the API, with the same field keys', async () => {
    expect(await err(api.addChild({ nickname: ' ', birthYear: 2025, birthMonth: 3 }))).toMatchObject({ status: 400, fieldErrors: { nickname: expect.any(Array) } })
    expect(await err(api.addChild({ nickname: 'Kid', birthYear: 2008, birthMonth: 6 }))).toMatchObject({ fieldErrors: { birthYear: ['The child must be under 18.'] } })
    expect(await err(api.addChild({ nickname: 'Kid', birthYear: 2027, birthMonth: 4 }))).toMatchObject({ fieldErrors: { birthYear: ['A due date can be at most 9 months ahead.'] } })
    expect(await err(api.addChild({ nickname: 'Kid', birthYear: 2025, birthMonth: 13 }))).toMatchObject({ fieldErrors: { birthMonth: expect.any(Array) } })
  })

  it('allows at most 10 children', async () => {
    for (let i = 0; i < 10; i++) await api.addChild({ nickname: `Kid ${i}`, birthYear: 2020, birthMonth: 1 })

    expect(await err(api.addChild({ nickname: 'One more', birthYear: 2020, birthMonth: 1 }))).toMatchObject({ status: 409, title: 'child_limit_reached' })
  })

  it('edits and removes, and 404s afterwards', async () => {
    const { id } = await api.addChild({ nickname: 'Kid', birthYear: 2025, birthMonth: 3 })

    expect(await api.updateChild(id, { nickname: 'Renamed', birthYear: 2022, birthMonth: 1 })).toMatchObject({ nickname: 'Renamed', ageRange: { key: '3-5y' } })
    await api.removeChild(id)
    expect(await err(api.getChild(id))).toMatchObject({ status: 404, title: 'child_not_found' })
  })

  it('builds the dashboard oldest first with stage, summary and one milestone', async () => {
    await api.addChild({ nickname: 'Baby', birthYear: 2026, birthMonth: 8 })
    await api.addChild({ nickname: 'Toddler', birthYear: 2024, birthMonth: 10 })

    const dash = await api.getDashboard()

    expect(dash.displayName).toBe('Dana')
    expect(dash.children.map((c) => c.nickname)).toEqual(['Toddler', 'Baby'])
    expect(dash.children[0].stage?.name).toBe('12–35 months')
    expect(dash.children[0].stage?.summary).toMatch(/^Toddlers are on the move/)
    expect(dash.children[0].stage?.milestones).toEqual([expect.objectContaining({ title: 'Walking and first words' })])
  })

  it('lists Monthly groups and this month\'s move', async () => {
    await api.addChild({ nickname: 'Seven', birthYear: 2025, birthMonth: 11 })   // 7 months
    await api.addChild({ nickname: 'Older', birthYear: 2022, birthMonth: 1 })    // 4 years 5 months

    const { groups, recentMoves } = await api.getGroups()

    expect(groups.map((g) => g.name)).toEqual(['Month 7', '3–5 years'])
    expect(recentMoves).toEqual([{ from: 'Month 6', to: 'Month 7', movedOn: '2026-06-01' }])
  })

  it('refuses signed-out users', async () => {
    await stubAuthApi.logout()
    expect(await err(api.listChildren())).toMatchObject({ status: 401 })
  })
})
