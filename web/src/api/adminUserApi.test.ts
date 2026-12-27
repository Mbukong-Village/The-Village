import { describe, expect, it, vi } from 'vitest'
import { createApiClient } from '@village/client/api/apiClient'
import { stubAdminUserApi, stubAuthApi, stubSetRoles, stubSignedInUser } from '@village/client/api/stubAuthApi'
import { STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import { ApiError } from '@village/client/api/types'
import { DEMO } from '../test/renderApp'
import { WRITER, writerPosts } from '../test/staff'

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })

function client(...responses: Response[]) {
  const fetchFn = vi.fn<typeof fetch>()
  for (const r of responses) fetchFn.mockResolvedValueOnce(r)
  return { api: createApiClient('http://api.test/', fetchFn), fetchFn }
}

const code = (p: Promise<unknown>) => p.then(() => 'ok', (e: ApiError) => `${e.status} ${e.title}`)

// Wren (a Parent) exists; Dana signs in with `roles`. Returns Wren's id.
async function wrenAndDanaAs(...roles: string[]) {
  await writerPosts('Hello')
  await stubAuthApi.login(WRITER.email, WRITER.password)
  const wren = stubSignedInUser()!.id
  await stubAuthApi.logout()
  stubSetRoles(DEMO.email, ['Parent', ...roles])
  await stubAuthApi.login(DEMO.email, DEMO.password)
  return wren
}

describe('Admin user calls (real client)', () => {
  it('lists people with the search and status in the query string', async () => {
    const page = { page: 2, pageSize: 20, total: 0, items: [] }
    const { api, fetchFn } = client(json(200, page))
    expect(await api.listUsers({ page: 2, q: ' Ann ', status: 'suspended' })).toEqual(page)
    expect(fetchFn.mock.calls[0][0]).toBe('http://api.test/api/v1/users?page=2&q=Ann&status=suspended')
  })

  it('suspends with a reason, and sends a reset link with no body', async () => {
    const { api, fetchFn } = client(json(200, { id: 'u1', status: 'suspended' }), new Response(null, { status: 204 }))
    expect(await api.setUserStatus('u1', 'suspended', 'Rude')).toEqual({ id: 'u1', status: 'suspended' })
    expect(fetchFn.mock.calls[0][0]).toBe('http://api.test/api/v1/users/u1/status')
    expect(fetchFn.mock.calls[0][1]).toMatchObject({ method: 'PATCH' })
    expect(JSON.parse(fetchFn.mock.calls[0][1]!.body as string)).toEqual({ status: 'suspended', reason: 'Rude' })

    await api.sendPasswordReset('u1')
    expect(fetchFn.mock.calls[1][0]).toBe('http://api.test/api/v1/users/u1/password-reset')
    expect(fetchFn.mock.calls[1][1]).toMatchObject({ method: 'POST', body: undefined })
  })

  it('turns refusals into ApiError codes', async () => {
    const { api } = client(json(403, { title: 'CannotSuspendAdmin', status: 403 }))
    expect(await code(api.setUserStatus('u1', 'suspended', 'x'))).toBe('403 CannotSuspendAdmin')
  })
})

describe('Admin user calls (stand-in)', () => {
  it('lets an Admin find people by part of the email or name, and by status', async () => {
    const wren = await wrenAndDanaAs('Admin')
    const found = await stubAdminUserApi.listUsers({ q: 'WREN' })
    expect(found.items.map((u) => u.id)).toEqual([wren])
    expect(found.items[0]).toMatchObject({ email: WRITER.email, displayName: 'Wren', status: 'active', roles: ['Parent'] })
    expect((await stubAdminUserApi.listUsers({ status: 'suspended' })).total).toBe(0)
  })

  it("keeps the list to Admins", async () => {
    await wrenAndDanaAs('Moderator')
    expect(await code(stubAdminUserApi.listUsers())).toBe('403 Forbidden')
    await stubAuthApi.logout()
    expect(await code(stubAdminUserApi.listUsers())).toBe('401 Unauthorized')
  })

  it('lets a Moderator suspend and lift; a suspended person can no longer post', async () => {
    const wren = await wrenAndDanaAs('Moderator')
    expect(await stubAdminUserApi.setUserStatus(wren, 'suspended', 'Rude replies')).toEqual({ id: wren, status: 'suspended' })
    await stubAuthApi.logout()
    await stubAuthApi.login(WRITER.email, WRITER.password)
    expect(stubSignedInUser()!.status).toBe('suspended')
    expect(await code(stubPostApi.createPost(STUB_SLEEP_ID, { body: 'Still here?' }))).toBe('403 AccountSuspended')

    await stubAuthApi.logout()
    await stubAuthApi.login(DEMO.email, DEMO.password)
    await stubAdminUserApi.setUserStatus(wren, 'active', 'Talked it through')
    await stubAuthApi.logout()
    await stubAuthApi.login(WRITER.email, WRITER.password)
    expect(stubSignedInUser()!.status).toBe('active')
    expect(await code(stubPostApi.createPost(STUB_SLEEP_ID, { body: 'Back again' }))).toBe('ok')
  })

  it('needs a status and a reason, and refuses yourself, Admins and Parents', async () => {
    const wren = await wrenAndDanaAs('Moderator')
    const me = stubSignedInUser()!.id
    const bad = await stubAdminUserApi.setUserStatus(wren, 'suspended', '  ').catch((e: ApiError) => e)
    expect(bad).toBeInstanceOf(ApiError)
    expect((bad as ApiError).fieldErrors.reason).toBeDefined()
    expect(await code(stubAdminUserApi.setUserStatus(wren, 'suspended', 'x'.repeat(501)))).toBe('400 One or more validation errors occurred.')
    expect(await code(stubAdminUserApi.setUserStatus(me, 'suspended', 'Testing'))).toBe('403 CannotChangeOwnStatus')
    expect(await code(stubAdminUserApi.setUserStatus('nobody', 'suspended', 'Testing'))).toBe('404 Not Found')

    stubSetRoles(WRITER.email, ['Parent', 'Admin'])
    expect(await code(stubAdminUserApi.setUserStatus(wren, 'suspended', 'Testing'))).toBe('403 CannotSuspendAdmin')

    stubSetRoles(DEMO.email, ['Parent'])
    expect(await code(stubAdminUserApi.setUserStatus(wren, 'suspended', 'Testing'))).toBe('403 Forbidden')
  })

  it('sends at most three reset links per person an hour, for Admins only', async () => {
    const wren = await wrenAndDanaAs('Admin')
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    for (let i = 0; i < 3; i++) await stubAdminUserApi.sendPasswordReset(wren)
    expect(await code(stubAdminUserApi.sendPasswordReset(wren))).toBe('429 TooManyResets')
    expect(warn).toHaveBeenCalledTimes(3)
    expect(await code(stubAdminUserApi.sendPasswordReset('nobody'))).toBe('404 Not Found')

    stubSetRoles(DEMO.email, ['Parent', 'Moderator'])
    expect(await code(stubAdminUserApi.sendPasswordReset(wren))).toBe('403 Forbidden')
    warn.mockRestore()
  })
})
