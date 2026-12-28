import type { AdminUserApi } from './adminUserApi'
import type { AuthApi } from './authApi'
import { ApiError, ASSIGNABLE_ROLES, type Me, type RegisterRequest, type UpdateProfileRequest, type UserSummary } from './types'
import { MINIMUM_AGE, ageOn, isStrongPassword } from '../lib/rules'
import { stubDelay, stubStorage } from './stubStorage'
import { stubPersonalDataParts } from './stubPersonalData'

/*
 * In-browser stand-in for the real API. It follows the same rules and returns the same error
 * shapes, keeps its data in localStorage (so it survives reloads), and waits briefly to feel real.
 * Used by the page tests. New accounts are treated as already verified. Demo login: demo@village.test / Demo!pass1
 */

interface StubUser {
  me: Me
  password: string
  failedLogins: number
  lockedUntil: number
  createdAt?: string // missing for users saved before it was kept: they sort first
}
interface StubDb {
  users: Record<string, StubUser> // keyed by lower-case email
  sessionEmail: string | null
  resetTokens: Record<string, string> // token -> email
}

const KEY = 'village.stub-db'
const DELAY_MS = stubDelay(400)
const MAX_FAILED = 5
const LOCKOUT_MS = 15 * 60 * 1000
const EXPORTS_KEY = 'village.stub-exports' // user id -> last export time, for the hourly limit
const HOUR_MS = 60 * 60 * 1000
const STAFF_RESETS_KEY = 'village.stub-staff-resets' // user id -> times an Admin sent them a reset link
const RESETS_PER_PERSON_PER_HOUR = 3
const MAX_STATUS_REASON = 500
const MAX_SEARCH = 200

const wait = () => new Promise((r) => setTimeout(r, DELAY_MS))

function load(): StubDb {
  const raw = stubStorage().getItem(KEY)
  if (raw) return JSON.parse(raw) as StubDb
  const db: StubDb = { users: {}, sessionEmail: null, resetTokens: {} }
  db.users['demo@village.test'] = {
    password: 'Demo!pass1',
    failedLogins: 0,
    lockedUntil: 0,
    me: {
      id: crypto.randomUUID(),
      email: 'demo@village.test',
      status: 'active',
      emailVerified: true,
      mustVerifyEmail: false,
      roles: ['Parent'],
      pendingRoles: [],
      profileComplete: true,
      profile: {
        firstName: 'Dana', lastName: 'Demo', displayName: 'Dana', dateOfBirth: '1990-04-12',
        phone: null, avatarUrl: null, bio: null, profileCompletedAt: new Date().toISOString(),
      },
    },
  }
  save(db)
  return db
}

const save = (db: StubDb) => stubStorage().setItem(KEY, JSON.stringify(db))

/** A stub user's display name (as PublicProfile shows it), for the posts stub. */
export function stubDisplayNameOf(userId: string): string | null {
  const user = Object.values(load().users).find((u) => u.me.id === userId)
  return user?.me.profile?.displayName?.trim() || null
}

/** The stub's signed-in user, for the other stub APIs. */
let resent = 0
/** For tests: how many times a new verification link was asked for. */
export const stubResentCount = () => resent

/** For tests: give a stub account roles (e.g. Moderator, Admin), as an Admin or the config would. */
export function stubSetRoles(email: string, roles: string[]) {
  const db = load()
  const user = db.users[email.trim().toLowerCase()]
  if (!user) throw new Error(`No stub user ${email}`)
  user.me.roles = roles
  save(db)
}

export function stubSignedInUser(): Me | null {
  const db = load()
  return db.sessionEmail ? view(db.users[db.sessionEmail]?.me) : null
}

// The stub works like the API with verification on: an unverified email must be verified to post.
function view(me: Me | undefined): Me | null {
  return me ? { ...me, mustVerifyEmail: !me.emailVerified } : null
}

const validation = (errors: Record<string, string[]>) =>
  new ApiError(400, 'One or more validation errors occurred.', undefined, errors)

export const stubAuthApi: AuthApi = {
  async register(req: RegisterRequest) {
    await wait()
    const db = load()
    const email = req.email.trim().toLowerCase()
    const errors: Record<string, string[]> = {}
    if (!isStrongPassword(req.password)) errors.password = ['Password does not meet the rules.']
    if (!req.dateOfBirth) errors.dateOfBirth = ['A valid date of birth is required.']
    else if (ageOn(req.dateOfBirth) < MINIMUM_AGE)
      errors.dateOfBirth = [`Children under ${MINIMUM_AGE} can't register. A parent must add them to their account.`]
    if (db.users[email]) errors.DuplicateEmail = [`Email '${req.email}' is already taken.`]
    if (Object.keys(errors).length) throw validation(errors)

    const isParent = req.role === 'Parent'
    const id = crypto.randomUUID()
    db.users[email] = {
      password: req.password,
      failedLogins: 0,
      lockedUntil: 0,
      createdAt: new Date().toISOString(),
      me: {
        id,
        email,
        status: 'active',
        emailVerified: true,
        mustVerifyEmail: false,
        roles: isParent ? ['Parent'] : [],
        // As the API: Specialists wait for an Admin; Mentors apply separately (SPEC.md Sprint 7), so nothing is pending yet.
        pendingRoles: req.role === 'Specialist' ? ['Specialist'] : [],
        profileComplete: false,
        profile: {
          firstName: null, lastName: null, displayName: null, dateOfBirth: req.dateOfBirth,
          phone: null, avatarUrl: null, bio: null, profileCompletedAt: null,
        },
      },
    }
    save(db)
    return { id, status: 'active' as const }
  },

  async verifyEmail() {
    await wait() // stub accounts are verified when they're created
  },

  async resendVerification() {
    await wait()
    if (!stubSignedInUser()) throw new ApiError(401, 'unauthorized')
    resent += 1 // nothing is emailed; tests read stubResentCount()
  },

  async login(email, password) {
    await wait()
    const db = load()
    const user = db.users[email.trim().toLowerCase()]
    if (user && user.lockedUntil > Date.now())
      throw new ApiError(401, 'locked_out', 'Account locked. Try again later.')
    if (!user || user.password !== password) {
      if (user && ++user.failedLogins >= MAX_FAILED) {
        user.lockedUntil = Date.now() + LOCKOUT_MS
        user.failedLogins = 0
        save(db)
        throw new ApiError(401, 'locked_out', 'Account locked. Try again later.')
      }
      save(db)
      throw new ApiError(401, 'invalid_credentials', 'Email or password is incorrect.')
    }
    user.failedLogins = 0
    db.sessionEmail = user.me.email
    save(db)
  },

  async logout() {
    await wait()
    const db = load()
    db.sessionEmail = null
    save(db)
  },

  async getMe() {
    await wait()
    const db = load()
    return db.sessionEmail ? view(db.users[db.sessionEmail]?.me) : null
  },

  async updateProfile(req: UpdateProfileRequest) {
    await wait()
    const db = load()
    const user = db.sessionEmail ? db.users[db.sessionEmail] : undefined
    if (!user?.me.profile) throw new ApiError(401, 'unauthorized')
    const errors: Record<string, string[]> = {}
    for (const field of ['firstName', 'lastName', 'displayName'] as const)
      if (!req[field]?.trim()) errors[field] = ['Required.']
    if (Object.keys(errors).length) throw validation(errors)

    const p = user.me.profile
    p.firstName = req.firstName.trim()
    p.lastName = req.lastName.trim()
    p.displayName = req.displayName.trim()
    p.phone = req.phone?.trim() || null
    p.bio = req.bio?.trim() || null
    p.profileCompletedAt ??= new Date().toISOString()
    user.me.profileComplete = true
    save(db)
    return view(user.me)!
  },

  async forgotPassword(email) {
    await wait()
    const db = load()
    const key = email.trim().toLowerCase()
    if (db.users[key]) {
      const token = crypto.randomUUID()
      db.resetTokens[token] = key
      save(db)
      // Same as the API in development: the "email" is written to the log.
      console.warn(`[DEV EMAIL] Password reset: ${location.origin}/reset-password?email=${encodeURIComponent(key)}&token=${token}`)
    }
  },

  async resetPassword(email, token, newPassword) {
    await wait()
    const db = load()
    const key = email.trim().toLowerCase()
    if (db.resetTokens[token] !== key || !db.users[key])
      throw new ApiError(400, 'invalid_link', 'This link is invalid or has expired.')
    if (!isStrongPassword(newPassword)) throw validation({ password: ['Password does not meet the rules.'] })
    db.users[key].password = newPassword
    db.users[key].lockedUntil = 0
    delete db.resetTokens[token]
    save(db)
  },

  // As DELETE /users/me: Admins (on the owner's list) are refused, then the password with the sign-in
  // lockout; every registered stub then removes or hands over its part, and the account goes.
  async deleteAccount(password) {
    await wait()
    const db = load()
    const user = db.sessionEmail ? db.users[db.sessionEmail] : undefined
    if (!user) throw new ApiError(401, 'unauthorized')
    if (user.me.roles.includes('Admin'))
      throw new ApiError(409, 'AdminListed', "Admin accounts can't be deleted here. Ask the owner to take your email off the Admin list first.")
    if (user.lockedUntil > Date.now()) throw new ApiError(429, 'LockedOut', 'Too many wrong passwords. Try again later.')
    if (user.password !== password) {
      if (++user.failedLogins >= MAX_FAILED) {
        user.lockedUntil = Date.now() + LOCKOUT_MS
        user.failedLogins = 0
        save(db)
        throw new ApiError(429, 'LockedOut', 'Too many wrong passwords. Try again later.')
      }
      save(db)
      throw new ApiError(400, 'PasswordIncorrect', "That password isn't right.")
    }
    for (const [, part] of stubPersonalDataParts()) part.remove(user.me.id)
    const after = load() // the parts saved their own stores; this one is reread so nothing is lost
    delete after.users[user.me.email]
    after.sessionEmail = null
    save(after)
  },

  async exportData() {
    await wait()
    const me = stubSignedInUser()
    const db = load()
    const user = db.sessionEmail ? db.users[db.sessionEmail] : undefined
    if (!me || !user) throw new ApiError(401, 'unauthorized')
    const last: Record<string, number> = JSON.parse(stubStorage().getItem(EXPORTS_KEY) ?? '{}')
    if (Date.now() - (last[me.id] ?? 0) < HOUR_MS) throw new ApiError(429, 'RateLimited', 'Too many requests.')
    last[me.id] = Date.now()
    stubStorage().setItem(EXPORTS_KEY, JSON.stringify(last))
    const data: Record<string, unknown> = {
      account: { email: me.email, status: me.status, roles: me.roles, profile: me.profile },
    }
    for (const [key, part] of stubPersonalDataParts()) data[key] = part.export(me.id)
    return { exportedAt: new Date().toISOString(), data }
  },
}

// The signed-in stub user, or 401; then 403 unless they have one of `roles`.
function staff(db: StubDb, roles: string[]): StubUser {
  const me = db.sessionEmail ? db.users[db.sessionEmail] : undefined
  if (!me) throw new ApiError(401, 'Unauthorized')
  if (!me.me.roles.some((r) => roles.includes(r))) throw new ApiError(403, 'Forbidden')
  return me
}

const byId = (db: StubDb, id: string) => Object.values(db.users).find((u) => u.me.id === id)

/* The Admin's people tools, following the API's rules (AdminUserEndpoints). */
export const stubAdminUserApi: AdminUserApi = {
  async listUsers(query = {}) {
    await wait()
    const db = load()
    staff(db, ['Admin'])
    const q = query.q?.trim().toLowerCase() ?? ''
    if (q.length > MAX_SEARCH) throw validation({ q: [`Search for at most ${MAX_SEARCH} characters.`] })
    const page = Math.max(query.page ?? 1, 1)
    const pageSize = Math.min(Math.max(query.pageSize ?? 20, 1), 100)
    const all = Object.values(db.users)
      .filter((u) => !q || u.me.email.includes(q) || (u.me.profile?.displayName ?? '').toLowerCase().includes(q))
      .filter((u) => !query.status || u.me.status === query.status)
      .filter((u) => !query.requests || u.me.pendingRoles.length > 0)
      .sort((a, b) => (a.createdAt ?? '').localeCompare(b.createdAt ?? ''))
    const items: UserSummary[] = all.slice((page - 1) * pageSize, page * pageSize).map((u) => ({
      id: u.me.id, email: u.me.email, status: u.me.status, emailVerified: u.me.emailVerified,
      roles: [...u.me.roles].sort(), displayName: u.me.profile?.displayName ?? null, createdAt: u.createdAt ?? new Date(0).toISOString(),
      pendingRoles: [...u.me.pendingRoles].sort(),
    }))
    return { page, pageSize, total: all.length, items }
  },

  async setUserStatus(id, status, reason) {
    await wait()
    const db = load()
    const me = staff(db, ['Moderator', 'Admin'])
    const errors: Record<string, string[]> = {}
    if (status !== 'suspended' && status !== 'active') errors.status = ['Use suspended or active.']
    const trimmed = reason?.trim() ?? ''
    if (!trimmed || trimmed.length > MAX_STATUS_REASON) errors.reason = [`Give a reason of 1 to ${MAX_STATUS_REASON} characters.`]
    if (Object.keys(errors).length) throw validation(errors)
    const user = byId(db, id)
    if (!user) throw new ApiError(404, 'Not Found')
    if (user === me) throw new ApiError(403, 'CannotChangeOwnStatus', "You can't change your own status.")
    if (user.me.roles.includes('Admin')) throw new ApiError(403, 'CannotSuspendAdmin', "Admins can't be suspended.")
    user.me.status = status
    save(db)
    return { id, status }
  },

  async setUserRoles(id, roles) {
    await wait()
    const db = load()
    staff(db, ['Admin'])
    const unknown = roles.filter((r) => !(ASSIGNABLE_ROLES as readonly string[]).includes(r))
    if (unknown.length) throw validation({ roles: [`Unknown role(s): ${unknown.join(', ')}.`] })
    const user = byId(db, id)
    if (!user) throw new ApiError(404, 'Not Found')
    // Admin (configuration) and Creator (its own endpoint) stay as they are.
    const kept = user.me.roles.filter((r) => r === 'Admin' || r === 'Creator')
    user.me.roles = [...new Set([...kept, ...roles])].sort()
    user.me.pendingRoles = user.me.pendingRoles.filter((r) => !roles.includes(r as never))
    save(db)
    return structuredClone(user.me)
  },

  async rejectRoleRequest(id, role, reason) {
    await wait()
    const db = load()
    staff(db, ['Admin'])
    const trimmed = reason?.trim() ?? ''
    if (!trimmed || trimmed.length > MAX_STATUS_REASON) throw validation({ reason: [`Give a reason of 1 to ${MAX_STATUS_REASON} characters.`] })
    const user = byId(db, id)
    const pending = user?.me.pendingRoles.find((r) => r.toLowerCase() === role.toLowerCase())
    if (!user || !pending) throw new ApiError(404, 'Not Found')
    user.me.pendingRoles = user.me.pendingRoles.filter((r) => r !== pending)
    save(db)
  },

  async sendPasswordReset(id) {
    await wait()
    const db = load()
    staff(db, ['Admin'])
    const user = byId(db, id)
    if (!user) throw new ApiError(404, 'Not Found')
    if (!user.me.emailVerified)
      throw new ApiError(409, 'EmailNotVerified', "This person hasn't verified their email, so a reset link can't be sent to it.")
    const sent: Record<string, number[]> = JSON.parse(stubStorage().getItem(STAFF_RESETS_KEY) ?? '{}')
    const recent = (sent[id] ?? []).filter((t) => Date.now() - t < HOUR_MS)
    if (recent.length >= RESETS_PER_PERSON_PER_HOUR)
      throw new ApiError(429, 'TooManyResets', 'A reset link was sent to this person several times in the last hour. Try again later.')
    sent[id] = [...recent, Date.now()]
    stubStorage().setItem(STAFF_RESETS_KEY, JSON.stringify(sent))
    const token = crypto.randomUUID()
    db.resetTokens[token] = user.me.email
    save(db)
    console.warn(`[DEV EMAIL] Password reset: ${location.origin}/reset-password?email=${encodeURIComponent(user.me.email)}&token=${token}`)
  },
}

