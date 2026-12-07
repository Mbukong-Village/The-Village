import { describe, expect, it, vi } from 'vitest'
import { createApiClient } from './apiClient'
import { ApiError } from './types'
import { friendlyError } from '../lib/errors'

const json = (status: number, body: unknown, type = 'application/json') =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': type } })

function setup(...responses: Response[]) {
  const fetchFn = vi.fn<typeof fetch>()
  for (const r of responses) fetchFn.mockResolvedValueOnce(r)
  return { api: createApiClient('http://api.test/', fetchFn), fetchFn }
}

describe('apiClient', () => {
  it('logs in with a cookie session, sending JSON and credentials to the configured address', async () => {
    const { api, fetchFn } = setup(new Response(null, { status: 200 }))

    await api.login('ann@example.com', 'Str0ng!pass')

    const [url, init] = fetchFn.mock.calls[0]
    expect(url).toBe('http://api.test/api/v1/auth/login?useCookies=true')
    expect(init).toMatchObject({ method: 'POST', credentials: 'include', headers: { 'Content-Type': 'application/json' } })
    expect(JSON.parse(init!.body as string)).toEqual({ email: 'ann@example.com', password: 'Str0ng!pass' })
  })

  it('loads the current user from /users/me', async () => {
    const me = { id: '1', email: 'ann@example.com', roles: ['Parent'] }
    const { api, fetchFn } = setup(json(200, me))

    expect(await api.getMe()).toEqual(me)
    expect(fetchFn.mock.calls[0][0]).toBe('http://api.test/api/v1/users/me')
    expect(fetchFn.mock.calls[0][1]).toMatchObject({ method: 'GET', credentials: 'include' })
  })

  it('treats 401 from /users/me as signed out', async () => {
    const { api } = setup(new Response(null, { status: 401 }))
    expect(await api.getMe()).toBeNull()
  })

  it('turns problem+json into ApiError with the machine title', async () => {
    const { api } = setup(json(401, { title: 'locked_out', detail: 'Account locked.' }, 'application/problem+json'))

    const err = await api.login('a@b.co', 'x').catch((e) => e)

    expect(err).toBeInstanceOf(ApiError)
    expect(err).toMatchObject({ status: 401, title: 'locked_out', message: 'Account locked.' })
  })

  it('keeps validation errors per field', async () => {
    const { api } = setup(json(400, {
      title: 'One or more validation errors occurred.',
      errors: { DuplicateEmail: ["Email 'a@b.co' is already taken."], dateOfBirth: ['Too young'] },
    }, 'application/problem+json'))

    const err = (await api.register({ email: 'a@b.co', password: 'x', dateOfBirth: '2020-01-01', role: 'Parent' }).catch((e) => e)) as ApiError

    expect(err.status).toBe(400)
    expect(Object.keys(err.fieldErrors)).toEqual(['DuplicateEmail', 'dateOfBirth'])
  })

  it('handles a rate-limit response with no body', async () => {
    const { api } = setup(new Response(null, { status: 429 }))

    const err = await api.forgotPassword('a@b.co').catch((e) => e)

    expect(err).toMatchObject({ status: 429, title: 'http_429' })
    expect(friendlyError(err)).toMatch(/wait a minute/)
  })

  it('resolves empty success responses (logout 204)', async () => {
    const { api, fetchFn } = setup(new Response(null, { status: 204 }))
    await expect(api.logout()).resolves.toBeUndefined()
    expect(fetchFn.mock.calls[0][1]).toMatchObject({ method: 'POST', body: undefined })
  })

  it('sends profile updates with PUT and returns the updated user', async () => {
    const { api, fetchFn } = setup(json(200, { id: '1', profileComplete: true }))
    const me = await api.updateProfile({ firstName: 'Ann', lastName: 'Lee', displayName: 'Ann L' })
    expect(me.profileComplete).toBe(true)
    expect(fetchFn.mock.calls[0][1]).toMatchObject({ method: 'PUT' })
  })
})
