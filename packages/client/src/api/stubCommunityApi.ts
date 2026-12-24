import type { CommunityApi } from './communityApi'
import { stubSignedInUser } from './stubAuthApi'
import { stubChildrenOf } from './stubFamilyApi'
import { ApiError, type Community, type CommunityKind, type CommunityPage, type CommunityQuery, type MyStatus } from './types'
import { AGE_RANGES, HIGHEST_MONTH_GROUP, ageLabel, ageRangeFor, monthsOld } from '../lib/childRules'
import { stubDelay, stubStorage } from './stubStorage'
import { stubRegisterPersonalData } from './stubPersonalData'

/*
 * In-browser stand-in for the communities API, used by the page tests. Same rules and error shapes
 * as api/Api/Communities (CommunityService, MembershipRules); memberships kept in localStorage.
 * - Monthly communities follow the signed-in parent's children, like the daily job: joined
 *   automatically, ended when a child grows past them, never re-added after an opt-out.
 * - Parents see every community; Mentors and Specialists Topic ones only; no role: 403.
 * - Archived and unknown communities are 404 community_not_found.
 * Topic texts and age tags match the API's seed (api/Api/Data/CommunitySeed.cs);
 * member counts start from made-up numbers so the screens look lived in.
 */

interface CatalogEntry {
  id: string
  key: string | null // Monthly: 'expecting', 'month-7', 'range-3-5y'
  name: string
  description: string | null
  kind: CommunityKind
  ageRanges: string[]
  monthNumber: number | null
  baseMembers: number
  archived: boolean
}

interface Row { current: boolean; optedOut: boolean }
type StubDb = Record<string, Record<string, Row>> // userId → communityId → row

const KEY = 'village.stub-communities'
const DELAY_MS = stubDelay(400)
const wait = () => new Promise((r) => setTimeout(r, DELAY_MS))
const load = (): StubDb => JSON.parse(stubStorage().getItem(KEY) ?? '{}') as StubDb
const save = (db: StubDb) => stubStorage().setItem(KEY, JSON.stringify(db))

// Deleting an account removes its memberships; export lists the communities by name.
stubRegisterPersonalData('communities', {
  export: (userId) => Object.entries(load()[userId] ?? {}).filter(([, row]) => row.current)
    .map(([id]) => CATALOG.find((c) => c.id === id)?.name ?? id),
  remove: (userId) => { const db = load(); delete db[userId]; save(db) },
})

const CREATED_AT = '2026-12-08T00:00:00+00:00'
const ALL = AGE_RANGES.map((r) => r.key)
const EARLY = ['expecting', '0-11m', '12-35m', '3-5y']

const topic = (n: number, name: string, description: string, ageRanges: string[], baseMembers: number): CatalogEntry => ({
  id: `7e57c0de-0000-4000-8000-${String(n).padStart(12, '0')}`, key: null, name,
  description, kind: 'topic', ageRanges, monthNumber: null, baseMembers, archived: false,
})

/** The stub id of a Monthly community, from its key ('month-7'). The family stub uses it too. */
export const monthlyCommunityId = (key: string) => `stub-monthly-${key}`

const monthly = (key: string, name: string, monthNumber: number | null, baseMembers: number): CatalogEntry => ({
  id: monthlyCommunityId(key), key, name, description: null, kind: 'monthly', ageRanges: [], monthNumber, baseMembers, archived: false,
})

export const STUB_ARCHIVED_ID = 'stub-archived-topic'

const CATALOG: CatalogEntry[] = [
  topic(1, 'Sleep', 'Naps, night waking, routines and getting some rest yourself.', EARLY, 214),
  topic(2, 'Feeding and Nutrition', 'Breast, bottle, first foods and fussy eaters.', EARLY, 167),
  topic(3, 'Potty Training', 'Getting ready, accidents and what worked for other families.', ['12-35m', '3-5y'], 88),
  topic(4, 'Working Parents', 'Childcare, going back to work and balancing it all.', ALL, 142),
  topic(5, 'Starting School', 'Getting ready for school and the first year.', ['3-5y', '6-8y'], 61),
  topic(6, 'Screen Time', 'Phones, tablets and TV: how much, when and what.', ['12-35m', '3-5y', '6-8y', '9-12y', '13-17y'], 97),
  topic(7, 'Health and Wellbeing', 'Everyday health questions, checkups and growing well.', ALL, 120),
  topic(8, 'Parent Self-care', 'Looking after yourself while you look after them.', ALL, 133),
  { ...topic(99, 'Single Parents', 'An archived community.', ALL, 0), id: STUB_ARCHIVED_ID, archived: true },
  monthly('expecting', 'Expecting', null, 31),
  ...Array.from({ length: HIGHEST_MONTH_GROUP + 1 }, (_, m) => monthly(`month-${m}`, `Month ${m}`, m, 12 + ((m * 7) % 23))),
  ...AGE_RANGES.filter((r) => r.max !== null && r.max > HIGHEST_MONTH_GROUP)
    .map((r) => monthly(`range-${r.key}`, r.label, r.min, 40)),
]

const notFound = () => new ApiError(404, 'community_not_found', 'Community not found.')
const validation = (errors: Record<string, string[]>) =>
  new ApiError(400, 'One or more validation errors occurred.', undefined, errors)

interface Viewer { id: string; isParent: boolean; monthlyKeys: Set<string>; ageRangeKeys: Set<string>; rows: Record<string, Row> }

function monthlyKeyFor(months: number): string | undefined {
  if (months < 0) return 'expecting'
  if (months <= HIGHEST_MONTH_GROUP) return `month-${months}`
  const range = ageRangeFor(months)
  return range ? `range-${range.key}` : undefined
}

// The signed-in user, with their Monthly memberships brought up to date (as the API does first).
function viewer(): Viewer {
  const me = stubSignedInUser()
  if (!me) throw new ApiError(401, 'unauthorized')
  if (!me.roles.some((r) => ['Parent', 'Mentor', 'Specialist', 'Moderator', 'Admin'].includes(r)))
    throw new ApiError(403, 'forbidden')

  const ages = stubChildrenOf(me.id).map((c) => monthsOld(c.birthYear, c.birthMonth))
  const monthlyKeys = new Set(ages.map(monthlyKeyFor).filter((k): k is string => !!k))
  const ageRangeKeys = new Set(ages.map((m) => ageRangeFor(m < 0 ? null : m)?.key).filter((k): k is string => !!k))

  const db = load()
  const rows = (db[me.id] ??= {})
  for (const c of CATALOG.filter((c) => c.kind === 'monthly')) {
    const wanted = monthlyKeys.has(c.key!)
    const row = rows[c.id]
    if (wanted && !row) rows[c.id] = { current: true, optedOut: false }
    else if (wanted && row && !row.current && !row.optedOut) row.current = true
    else if (!wanted && row?.current) row.current = false
  }
  save(db)
  return { id: me.id, isParent: me.roles.includes('Parent'), monthlyKeys, ageRangeKeys, rows }
}

const visible = (v: Viewer) => CATALOG.filter((c) => !c.archived && (v.isParent || c.kind === 'topic'))

function find(v: Viewer, id: string): CatalogEntry {
  const c = visible(v).find((x) => x.id === id)
  if (!c) throw notFound()
  return c
}

function memberCount(c: CatalogEntry): number {
  return c.baseMembers + Object.values(load()).filter((rows) => rows[c.id]?.current).length
}

function statusFor(c: CatalogEntry, v: Viewer): MyStatus {
  const row = v.rows[c.id]
  if (row?.current) return 'member'
  if (c.kind === 'topic') return 'canJoin'
  if (!v.monthlyKeys.has(c.key!)) return 'notEligible'
  return row?.optedOut ? 'optedOut' : 'canJoin'
}

function toCommunity(c: CatalogEntry, v: Viewer): Community {
  const myStatus = statusFor(c, v)
  return {
    id: c.id, name: c.name, description: c.description, kind: c.kind, ageRanges: c.ageRanges,
    memberCount: memberCount(c), isMember: myStatus === 'member', myStatus,
    ageLabel: c.kind !== 'monthly' ? null
      : c.key === 'expecting' ? 'Expecting'
      : c.key!.startsWith('range-') ? c.name
      : ageLabel(c.monthNumber!),
    createdAt: CREATED_AT,
  }
}

// Same order as the API's natural_sort collation: by name, numbers in number order.
const byName = (a: CatalogEntry, b: CatalogEntry) => a.name.localeCompare(b.name, 'en', { numeric: true, sensitivity: 'base' })

function matchesAge(c: CatalogEntry, key: string): boolean {
  if (c.kind === 'topic') return c.ageRanges.includes(key)
  const range = AGE_RANGES.find((r) => r.key === key)!
  if (range.min === null || range.max === null) return c.key === 'expecting'
  return c.monthNumber !== null && c.monthNumber >= range.min && c.monthNumber <= range.max
}

function change(id: string, apply: (c: CatalogEntry, v: Viewer, row: Row | undefined) => Row | undefined): Community {
  const v = viewer()
  const c = find(v, id)
  const next = apply(c, v, v.rows[c.id])
  if (next) {
    const db = load()
    ;(db[v.id] ??= {})[c.id] = next
    save(db)
    v.rows[c.id] = next
  }
  return toCommunity(c, v)
}

/** For the posts stub: whether the signed-in user can see a community, is a member, and if it's archived. */
export function stubCommunityAccess(id: string): { visible: boolean; member: boolean; archived: boolean } {
  const v = viewer()
  const c = CATALOG.find((x) => x.id === id && (v.isParent || x.kind === 'topic'))
  return { visible: !!c, member: !!c && !!v.rows[id]?.current, archived: !!c?.archived }
}

/** For the posts stub: the name of an active (not archived) community, whoever is looking; null if none. */
export const stubCommunityName = (id: string): string | null =>
  CATALOG.find((c) => c.id === id && !c.archived)?.name ?? null

export const stubCommunityApi: CommunityApi = {
  async browseCommunities(query: CommunityQuery): Promise<CommunityPage> {
    await wait()
    const errors: Record<string, string[]> = {}
    const q = query.q?.trim() ?? ''
    if (q && (q.length < 2 || q.length > 100)) errors.q = ['Search with 2 to 100 characters.']
    if (query.kind && !['monthly', 'topic'].includes(query.kind)) errors.kind = ['Kind must be monthly or topic.']
    if (query.ageRange && !AGE_RANGES.some((r) => r.key === query.ageRange)) errors.ageRange = ['Unknown age range.']
    if (Object.keys(errors).length) throw validation(errors)

    const v = viewer()
    const needle = q.toLowerCase()
    const matches = visible(v)
      .filter((c) => !query.kind || c.kind === query.kind)
      .filter((c) => !needle || c.name.toLowerCase().includes(needle) || (c.description ?? '').toLowerCase().includes(needle))
      .filter((c) => !query.ageRange || matchesAge(c, query.ageRange))
      .sort(byName)
    const page = Math.max(query.page ?? 1, 1)
    const pageSize = Math.min(Math.max(query.pageSize ?? 20, 1), 50)
    return {
      page, pageSize, total: matches.length,
      items: matches.slice((page - 1) * pageSize, page * pageSize).map((c) => toCommunity(c, v)),
    }
  },

  async myCommunities() {
    await wait()
    const v = viewer()
    const sortOrder = (c: CatalogEntry) => (c.key === 'expecting' ? -1 : c.key!.startsWith('range-') ? 1000 + c.monthNumber! : c.monthNumber!)
    const mine = visible(v).filter((c) => v.rows[c.id]?.current)
    return [
      ...mine.filter((c) => c.kind === 'monthly').sort((a, b) => sortOrder(a) - sortOrder(b)),
      ...mine.filter((c) => c.kind === 'topic').sort(byName),
    ].map((c) => toCommunity(c, v))
  },

  async suggestedCommunities() {
    await wait()
    const v = viewer()
    return visible(v)
      .filter((c) => c.kind === 'topic' && !v.rows[c.id]?.current && c.ageRanges.some((r) => v.ageRangeKeys.has(r)))
      .map((c) => toCommunity(c, v))
      .sort((a, b) => b.memberCount - a.memberCount || a.name.localeCompare(b.name))
      .slice(0, 6)
  },

  async getCommunity(id) {
    await wait()
    const v = viewer()
    return toCommunity(find(v, id), v)
  },

  async joinCommunity(id) {
    await wait()
    return change(id, (c, v, row) => {
      if (row?.current) return undefined // joining twice changes nothing
      if (c.kind === 'monthly' && !v.monthlyKeys.has(c.key!))
        throw new ApiError(409, 'age_mismatch', 'This community is for parents of children of a different age.')
      return { current: true, optedOut: false } // rejoining clears an opt-out
    })
  },

  async leaveCommunity(id) {
    await wait()
    return change(id, (c, _v, row) => {
      if (!row?.current) return undefined // not a member: nothing to do
      return { current: false, optedOut: c.kind === 'monthly' }
    })
  },
}
