import type { FamilyApi } from './familyApi'
import { stubSignedInUser } from './stubAuthApi'
import { ApiError, type Child, type ChildRequest, type Dashboard, type DashboardChild, type FamilyGroups, type GroupMove } from './types'
import { monthlyCommunityId } from './stubCommunityApi'
import {
  AGE_RANGES, MAX_CHILDREN, ageLabel, ageRangeFor, birthDateError, groupNameFor, monthsOld,
  nicknameError,
} from '../lib/childRules'
import { stubDelay, stubStorage } from './stubStorage'

/*
 * In-browser stand-in for the family API, used by the page tests. Same rules, same error shapes,
 * data kept in localStorage per signed-in user. Stage text matches the API's [PLACEHOLDER] seed.
 * Groups follow the children's ages; everyone moves on the 1st of the month, as on the server.
 */

interface StubChild {
  id: string
  nickname: string
  birthYear: number
  birthMonth: number
  createdAt: string
}

type StubDb = Record<string, StubChild[]> // children keyed by the parent's user id

const KEY = 'village.stub-family'

// The Monthly community key for a group name ('Month 7' → 'month-7'), so group ids match stubCommunityApi's.
function groupKey(name: string): string {
  if (name === 'Expecting') return 'expecting'
  const month = /^Month (\d+)$/.exec(name)
  return month ? `month-${month[1]}` : `range-${AGE_RANGES.find((r) => r.label === name)!.key}`
}

const DELAY_MS = stubDelay(400)
const wait = () => new Promise((r) => setTimeout(r, DELAY_MS))
const load = (): StubDb => JSON.parse(stubStorage().getItem(KEY) ?? '{}') as StubDb
const save = (db: StubDb) => stubStorage().setItem(KEY, JSON.stringify(db))

/** The stub's children of a user (birth or due year and month), for the communities stub. */
export function stubChildrenOf(userId: string): { birthYear: number; birthMonth: number }[] {
  return (load()[userId] ?? []).map(({ birthYear, birthMonth }) => ({ birthYear, birthMonth }))
}

function parentId(): string {
  const me = stubSignedInUser()
  if (!me) throw new ApiError(401, 'unauthorized')
  if (!me.roles.includes('Parent')) throw new ApiError(403, 'forbidden')
  return me.id
}

const notFound = () => new ApiError(404, 'child_not_found', 'Child not found.')

function validate(req: ChildRequest): { nickname: string } {
  const errors: Record<string, string[]> = {}
  const nickname = (req.nickname ?? '').trim()
  if (nicknameError(nickname)) errors.nickname = ['Must be 1 to 50 characters.']
  if (!req.birthMonth || req.birthMonth < 1 || req.birthMonth > 12) errors.birthMonth = ['Must be between 1 and 12.']
  else if (!req.birthYear) errors.birthYear = ['Required.']
  else {
    const months = monthsOld(req.birthYear, req.birthMonth)
    // The API decides "expecting" from the date, so check both ways like the engine does.
    if (birthDateError(req.birthYear, req.birthMonth, months < 0)) errors.birthYear = [months < 0 ? 'A due date can be at most 9 months ahead.' : 'The child must be under 18.']
  }
  if (Object.keys(errors).length) throw new ApiError(400, 'One or more validation errors occurred.', undefined, errors)
  return { nickname }
}

function toChild(c: StubChild): Child {
  const months = monthsOld(c.birthYear, c.birthMonth)
  const expecting = months < 0
  const range = ageRangeFor(expecting ? null : months)
  return {
    ...c,
    isExpecting: expecting,
    ageInMonths: expecting ? null : months,
    ageLabel: expecting ? 'Expecting' : range ? ageLabel(months) : '18+',
    ageRange: range ? { key: range.key, label: range.label } : null,
    journeyStage: range ? { id: range.stageId, name: range.label } : null,
  }
}

const byAge = (a: StubChild, b: StubChild) =>
  a.birthYear - b.birthYear || a.birthMonth - b.birthMonth || a.createdAt.localeCompare(b.createdAt)

const marker = '[PLACEHOLDER]'
function stage(name: string) {
  return {
    name,
    summary: `${marker} Summary of the ${name} stage.`,
    milestones: [1, 2, 3].map((n) => ({
      title: `${marker} ${name} milestone ${n}`,
      description: `${marker} Short description of milestone ${n} for the ${name} stage.`,
    })),
  }
}

// The group a child moved into on the 1st of this month, if it changed then.
function moveThisMonth(months: number): GroupMove | undefined {
  const to = groupNameFor(months)
  if (!to || months < 0) return undefined
  const from = months === 0 ? null : groupNameFor(months - 1)
  if (from === to) return undefined
  const now = new Date()
  const first = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1))
  return { from: from ?? null, to, movedOn: first.toISOString().slice(0, 10) }
}

export const stubFamilyApi: FamilyApi = {
  async listChildren() {
    await wait()
    return (load()[parentId()] ?? []).toSorted(byAge).map(toChild)
  },

  async getChild(id) {
    await wait()
    const c = (load()[parentId()] ?? []).find((x) => x.id === id)
    if (!c) throw notFound()
    return toChild(c)
  },

  async addChild(req) {
    await wait()
    const pid = parentId()
    const { nickname } = validate(req)
    const db = load()
    const list = db[pid] ?? []
    if (list.length >= MAX_CHILDREN)
      throw new ApiError(409, 'child_limit_reached', `A family can have at most ${MAX_CHILDREN} children.`)
    const child: StubChild = {
      id: crypto.randomUUID(), nickname, birthYear: req.birthYear, birthMonth: req.birthMonth,
      createdAt: new Date().toISOString(),
    }
    db[pid] = [...list, child]
    save(db)
    return toChild(child)
  },

  async updateChild(id, req) {
    await wait()
    const pid = parentId()
    const db = load()
    const c = (db[pid] ?? []).find((x) => x.id === id)
    if (!c) throw notFound()
    const { nickname } = validate(req)
    Object.assign(c, { nickname, birthYear: req.birthYear, birthMonth: req.birthMonth })
    save(db)
    return toChild(c)
  },

  async removeChild(id) {
    await wait()
    const pid = parentId()
    const db = load()
    const list = db[pid] ?? []
    if (!list.some((x) => x.id === id)) throw notFound()
    db[pid] = list.filter((x) => x.id !== id)
    save(db)
  },

  async getDashboard(): Promise<Dashboard> {
    await wait()
    const pid = parentId()
    const me = stubSignedInUser()!
    const children: DashboardChild[] = (load()[pid] ?? []).toSorted(byAge).map((c) => {
      const child = toChild(c)
      const range = child.ageRange && AGE_RANGES.find((r) => r.key === child.ageRange!.key)
      return {
        id: child.id, nickname: child.nickname, ageLabel: child.ageLabel, ageRange: child.ageRange,
        stage: range ? stage(range.label) : null,
      }
    })
    return { displayName: me.profile?.displayName ?? me.profile?.firstName ?? null, children }
  },

  async getGroups(): Promise<FamilyGroups> {
    await wait()
    const pid = parentId()
    const ages = (load()[pid] ?? []).map((c) => monthsOld(c.birthYear, c.birthMonth))
    const order = (name: string) => {
      if (name === 'Expecting') return -1
      const m = /^Month (\d+)$/.exec(name)
      return m ? Number(m[1]) : 1000 + AGE_RANGES.findIndex((r) => r.label === name)
    }
    const names = [...new Set(ages.map(groupNameFor).filter((n): n is string => !!n))].sort((a, b) => order(a) - order(b))
    const now = new Date().toISOString()
    const recentMoves = [...new Map(
      ages.map(moveThisMonth).filter((m): m is GroupMove => !!m).map((m) => [`${m.from}>${m.to}`, m]),
    ).values()]
    return {
      groups: names.map((name) => ({ id: monthlyCommunityId(groupKey(name)), name, kind: 'monthly' as const, joinedAt: now })),
      recentMoves,
    }
  },
}

