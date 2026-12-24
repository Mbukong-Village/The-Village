import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { STUB_ARCHIVED_ID, monthlyCommunityId, stubCommunityApi as api } from '@village/client/api/stubCommunityApi'
import { stubFamilyApi } from '@village/client/api/stubFamilyApi'
import { ApiError } from '@village/client/api/types'

// The stub must follow the same rules as the real API (api/Api/Communities), or page tests would
// pass against wrong behaviour. Today is fixed at 15 June 2026.
describe('stubCommunityApi', () => {
  const SLEEP = '7e57c0de-0000-4000-8000-000000000001'
  const POTTY = '7e57c0de-0000-4000-8000-000000000003'
  const month = (n: number) => monthlyCommunityId(`month-${n}`)
  const err = (p: Promise<unknown>) => p.then(() => undefined, (e: unknown) => e as ApiError)

  beforeEach(async () => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date(Date.UTC(2026, 5, 15, 12)))
    await stubAuthApi.login('demo@village.test', 'Demo!pass1')
  })
  afterEach(() => vi.useRealTimers())

  const addChild = (birthYear: number, birthMonth: number) => stubFamilyApi.addChild({ nickname: 'Bean', birthYear, birthMonth })

  // Signs in as a new Mentor or Specialist, approved (role granted) unless told otherwise.
  async function signInAs(role: 'Mentor' | 'Specialist', approved = true) {
    const email = `${role.toLowerCase()}-${crypto.randomUUID()}@village.test`
    await stubAuthApi.register({ email, password: 'Str0ng!pass', dateOfBirth: '1980-01-01', role })
    if (approved) {
      const db = JSON.parse(localStorage.getItem('village.stub-db')!)
      db.users[email].me.roles = [role]
      localStorage.setItem('village.stub-db', JSON.stringify(db))
    }
    await stubAuthApi.login(email, 'Str0ng!pass')
  }

  it('sorts by name with numbers in number order, 20 per page', async () => {
    const page1 = await api.browseCommunities({ kind: 'monthly' })
    const page3 = await api.browseCommunities({ kind: 'monthly', page: 3 })

    expect(page1.total).toBe(41)
    expect(page1.items).toHaveLength(20)
    expect(page1.items.slice(0, 8).map((c) => c.name)).toEqual(
      ['3–5 years', '6–8 years', '9–12 years', '13–17 years', 'Expecting', 'Month 0', 'Month 1', 'Month 2'])
    expect(page3.items).toHaveLength(1)
  })

  it('searches name and description ignoring case, and checks the search length', async () => {
    expect((await api.browseCommunities({ q: 'SLEEP' })).items.map((c) => c.name)).toEqual(['Sleep'])
    expect((await api.browseCommunities({ q: 'fussy' })).items.map((c) => c.name)).toEqual(['Feeding and Nutrition'])
    expect(await err(api.browseCommunities({ q: 'a' }))).toMatchObject({ status: 400, fieldErrors: { q: expect.any(Array) } })
  })

  it('filters by kind and age range: tags for Topic, months for Monthly', async () => {
    const toddler = (await api.browseCommunities({ ageRange: '12-35m', pageSize: 50 })).items.map((c) => c.name)

    expect(toddler).toContain('Potty Training')
    expect(toddler).toContain('Month 12')
    expect(toddler).not.toContain('Starting School')
    expect(toddler).not.toContain('Month 11')
    expect((await api.browseCommunities({ kind: 'topic', pageSize: 50 })).items.every((c) => c.kind === 'topic')).toBe(true)
  })

  it('puts the parent in their child’s month automatically, with labels and counts', async () => {
    await addChild(2025, 11) // 7 months

    const mine = await api.myCommunities()
    const month8 = await api.getCommunity(month(8))

    expect(mine.map((c) => [c.name, c.isMember, c.myStatus, c.ageLabel])).toEqual([['Month 7', true, 'member', '7 months']])
    expect(month8).toMatchObject({ isMember: false, myStatus: 'notEligible', ageLabel: '8 months' })
    expect(mine[0].memberCount).toBeGreaterThan(0)
  })

  it('joins a Topic at once; joining twice changes nothing; leaving ends it', async () => {
    const before = (await api.getCommunity(SLEEP)).memberCount

    const joined = await api.joinCommunity(SLEEP)
    const again = await api.joinCommunity(SLEEP)
    const left = await api.leaveCommunity(SLEEP)
    const leftAgain = await api.leaveCommunity(SLEEP)

    expect([joined.isMember, joined.memberCount]).toEqual([true, before + 1])
    expect([again.isMember, again.memberCount]).toEqual([true, before + 1])
    expect([left.myStatus, left.memberCount]).toEqual(['canJoin', before])
    expect(leftAgain.myStatus).toBe('canJoin')
  })

  it('keeps a Monthly opt-out until the parent rejoins, and refuses another age', async () => {
    await addChild(2025, 11)

    expect((await api.leaveCommunity(month(7))).myStatus).toBe('optedOut')
    expect((await api.getCommunity(month(7))).myStatus).toBe('optedOut') // not re-added automatically
    expect(await api.myCommunities()).toEqual([])
    expect((await api.joinCommunity(month(7))).myStatus).toBe('member')
    expect(await err(api.joinCommunity(month(8)))).toMatchObject({ status: 409, title: 'age_mismatch' })
  })

  it('treats archived and unknown communities as not found, and never lists them', async () => {
    for (const id of [STUB_ARCHIVED_ID, 'no-such-id'])
      for (const call of [api.getCommunity, api.joinCommunity, api.leaveCommunity])
        expect(await err(call(id))).toMatchObject({ status: 404, title: 'community_not_found' })
    expect((await api.browseCommunities({ q: 'Single' })).items).toEqual([])
  })

  it('suggests Topic communities for the children’s ages that the parent has not joined, at most 6', async () => {
    expect(await api.suggestedCommunities()).toEqual([])

    await addChild(2024, 10) // 20 months: 12–35m
    await api.joinCommunity(POTTY)
    const names = (await api.suggestedCommunities()).map((c) => c.name)

    expect(names.length).toBeLessThanOrEqual(6)
    expect(names).toContain('Screen Time')
    expect(names).not.toContain('Potty Training')
    expect(names).not.toContain('Starting School')
  })

  it('lists Monthly first, then Topic by name, in My communities', async () => {
    await addChild(2025, 11)
    await api.joinCommunity('7e57c0de-0000-4000-8000-000000000008') // Parent Self-care
    await api.joinCommunity(SLEEP)

    expect((await api.myCommunities()).map((c) => c.name)).toEqual(['Month 7', 'Parent Self-care', 'Sleep'])
  })

  it('shows Mentors and Specialists Topic communities only, and refuses those awaiting approval', async () => {
    await signInAs('Specialist')

    expect((await api.browseCommunities({ pageSize: 50 })).items.every((c) => c.kind === 'topic')).toBe(true)
    expect(await err(api.getCommunity(month(7)))).toMatchObject({ status: 404 })
    expect((await api.joinCommunity(SLEEP)).isMember).toBe(true)

    await signInAs('Mentor', false)
    expect(await err(api.browseCommunities({}))).toMatchObject({ status: 403 })
  })

  it('never returns members', async () => {
    await api.joinCommunity(SLEEP)
    const all = JSON.stringify([await api.browseCommunities({}), await api.myCommunities(), await api.getCommunity(SLEEP)])

    expect(all).not.toMatch(/"members"|userId|demo@village\.test/)
  })
})
