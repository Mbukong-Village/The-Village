import { describe, expect, it, vi } from 'vitest'
import { createApiClient } from '@village/client/api/apiClient'
import { ApiError } from '@village/client/api/types'
import { friendlyError } from '@village/client/lib/errors'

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

  describe('family', () => {
    it('calls the family endpoints with the right method, path and body', async () => {
      const child = { id: 'c1', nickname: 'Bean' }
      const { api, fetchFn } = setup(
        json(200, []), json(200, child), json(201, child), json(200, child), new Response(null, { status: 204 }),
        json(200, { displayName: 'Ann', children: [] }), json(200, { groups: [], recentMoves: [] }),
      )
      const req = { nickname: 'Bean', birthYear: 2025, birthMonth: 3 }

      await api.listChildren()
      await api.getChild('c1')
      await api.addChild(req)
      await api.updateChild('c1', req)
      await api.removeChild('c1')
      await api.getDashboard()
      await api.getGroups()

      const calls = fetchFn.mock.calls.map(([url, init]) => [init!.method, String(url).replace('http://api.test/api/v1', '')])
      expect(calls).toEqual([
        ['GET', '/family/children'],
        ['GET', '/family/children/c1'],
        ['POST', '/family/children'],
        ['PUT', '/family/children/c1'],
        ['DELETE', '/family/children/c1'],
        ['GET', '/family/dashboard'],
        ['GET', '/family/groups'],
      ])
      expect(JSON.parse(fetchFn.mock.calls[2][1]!.body as string)).toEqual(req)
      expect(fetchFn.mock.calls.every(([, init]) => init!.credentials === 'include')).toBe(true)
    })

    it('turns a 404 into ApiError child_not_found', async () => {
      const { api } = setup(json(404, { title: 'child_not_found', detail: 'Child not found.' }, 'application/problem+json'))

      expect(await api.getChild('nope').catch((e) => e)).toMatchObject({ status: 404, title: 'child_not_found' })
    })
  })
  it('browses communities with only the filters given, and unwraps mine and suggested', async () => {
    const page = { page: 1, pageSize: 20, total: 0, items: [] }
    const { api, fetchFn } = setup(json(200, page), json(200, page), json(200, { items: [{ id: 'c1' }] }), json(200, { items: [] }))

    expect(await api.browseCommunities({ q: 'sleep', kind: 'topic', ageRange: '', page: 2 })).toEqual(page)
    await api.browseCommunities({})
    expect(await api.myCommunities()).toEqual([{ id: 'c1' }])
    expect(await api.suggestedCommunities()).toEqual([])

    expect(fetchFn.mock.calls.map((c) => c[0])).toEqual([
      'http://api.test/api/v1/communities?q=sleep&kind=topic&page=2',
      'http://api.test/api/v1/communities',
      'http://api.test/api/v1/communities/mine',
      'http://api.test/api/v1/communities/suggested',
    ])
  })

  it('joins and leaves with POST, and gets one community', async () => {
    const c = { id: 'a b', isMember: true }
    const { api, fetchFn } = setup(json(200, c), json(200, c), json(200, c))

    await api.getCommunity('a b')
    await api.joinCommunity('a b')
    await api.leaveCommunity('a b')

    expect(fetchFn.mock.calls.map((x) => [x[1]!.method, x[0]])).toEqual([
      ['GET', 'http://api.test/api/v1/communities/a%20b'],
      ['POST', 'http://api.test/api/v1/communities/a%20b/join'],
      ['POST', 'http://api.test/api/v1/communities/a%20b/leave'],
    ])
  })

  it('calls the post endpoints with the cursor and request body', async () => {
    const page = { items: [], nextCursor: null }
    const { api, fetchFn } = setup(json(200, page), json(201, { id: 'p1' }), new Response(null, { status: 204 }))

    expect(await api.postFeed('c 1', 'a/b')).toEqual(page)
    await api.createPost('c1', { body: 'hi', confirmed: true })
    await api.deletePost('p1')

    expect(fetchFn.mock.calls.map(([url, init]) => [init!.method, url])).toEqual([
      ['GET', 'http://api.test/api/v1/communities/c%201/posts?cursor=a%2Fb'],
      ['POST', 'http://api.test/api/v1/communities/c1/posts'],
      ['DELETE', 'http://api.test/api/v1/posts/p1'],
    ])
    expect(JSON.parse(fetchFn.mock.calls[1][1]!.body as string)).toEqual({ body: 'hi', confirmed: true })
  })

  it('calls the comment, like, report and block endpoints', async () => {
    const ok = () => json(200, {})
    const { api, fetchFn } = setup(...Array.from({ length: 11 }, ok))

    await api.comments('p 1', 'c/9')
    await api.addComment('p1', { body: 'hi' })
    await api.editComment('c1', { body: 'hi again' })
    await api.deleteComment('c1')
    await api.likePost('p1')
    await api.unlikePost('p1')
    await api.likeComment('c1')
    await api.unlikeComment('c1')
    await api.reportComment('c1', 'spam', 'ad')
    await api.blockCommentAuthor('c1')
    await api.resendVerification()

    expect(fetchFn.mock.calls.map(([url, init]) => [init!.method, url])).toEqual([
      ['GET', 'http://api.test/api/v1/posts/p%201/comments?cursor=c%2F9'],
      ['POST', 'http://api.test/api/v1/posts/p1/comments'],
      ['PUT', 'http://api.test/api/v1/comments/c1'],
      ['DELETE', 'http://api.test/api/v1/comments/c1'],
      ['PUT', 'http://api.test/api/v1/posts/p1/like'],
      ['DELETE', 'http://api.test/api/v1/posts/p1/like'],
      ['PUT', 'http://api.test/api/v1/comments/c1/like'],
      ['DELETE', 'http://api.test/api/v1/comments/c1/like'],
      ['POST', 'http://api.test/api/v1/comments/c1/report'],
      ['POST', 'http://api.test/api/v1/comments/c1/block-author'],
      ['POST', 'http://api.test/api/v1/auth/resend-verification'],
    ])
    expect(JSON.parse(fetchFn.mock.calls[8][1]!.body as string)).toEqual({ reason: 'spam', note: 'ad' })
  })

  it('calls the review queue and Community Team endpoints', async () => {
    const ok = () => json(200, {})
    const { api, fetchFn } = setup(...Array.from({ length: 5 }, ok))

    await api.reviewQueue()
    await api.reviewQueue('n/1')
    await api.approvePost('p 1', '2026-12-09T10:00:00Z')
    await api.rejectPost('p1', '2026-12-09T10:00:00Z', 'Not here')
    await api.publishTeamPost('c 1', 'Welcome!')

    expect(fetchFn.mock.calls.map(([url, init]) => [init!.method, url])).toEqual([
      ['GET', 'http://api.test/api/v1/moderation/posts'],
      ['GET', 'http://api.test/api/v1/moderation/posts?cursor=n%2F1'],
      ['POST', 'http://api.test/api/v1/moderation/posts/p%201/approve'],
      ['POST', 'http://api.test/api/v1/moderation/posts/p1/reject'],
      ['POST', 'http://api.test/api/v1/admin/communities/c%201/team-posts'],
    ])
    const bodies = fetchFn.mock.calls.slice(2).map(([, init]) => JSON.parse(init!.body as string))
    expect(bodies).toEqual([
      { submittedAt: '2026-12-09T10:00:00Z' },
      { submittedAt: '2026-12-09T10:00:00Z', reason: 'Not here' },
      { body: 'Welcome!' },
    ])
  })

  it('keeps extra problem fields such as communityId and personalDetails', async () => {
    const problem = 'application/problem+json'
    const { api } = setup(
      json(403, { type: 'x', title: 'NotAMember', status: 403, detail: 'Join first.', communityId: 'c1', traceId: 't' }, problem),
      json(422, { title: 'PersonalDetailsWarning', personalDetails: ['PhoneNumber'] }, problem),
    )

    const refusal = (p: Promise<unknown>) => p.then(() => { throw new Error('expected a refusal') }, (e: unknown) => e as ApiError)
    const notMember = await refusal(api.getPost('p1'))
    const details = await refusal(api.createPost('c1', { body: 'call 555-123-4567' }))

    expect([notMember.title, notMember.extras]).toEqual(['NotAMember', { communityId: 'c1' }])
    expect(details.extras).toEqual({ personalDetails: ['PhoneNumber'] })
  })

  it('starts, finishes, reads and deletes videos at the video paths', async () => {
    const video = { id: 'v 1', status: 'processing' }
    const { api, fetchFn } = setup(
      json(201, { video, uploadUrl: 'https://upload.test/x', uploadExpiresAt: '2026-12-15T13:00:00Z' }),
      json(200, video), json(200, video), new Response(null, { status: 204 }),
    )
    const req = { communityId: 'c1', title: 'T', fileName: 'a.mp4', contentType: 'video/mp4', sizeBytes: 10, confirmedRights: true }

    expect((await api.startUpload(req)).uploadUrl).toBe('https://upload.test/x')
    await api.finishUpload('v 1')
    await api.getVideo('v 1')
    await api.deleteVideo('v 1')

    expect(fetchFn.mock.calls.map(([url, init]) => `${init!.method} ${url as string}`)).toEqual([
      'POST http://api.test/api/v1/videos/uploads',
      'POST http://api.test/api/v1/videos/v%201/uploaded',
      'GET http://api.test/api/v1/videos/v%201',
      'DELETE http://api.test/api/v1/videos/v%201',
    ])
    expect(JSON.parse(fetchFn.mock.calls[0][1]!.body as string)).toEqual(req)
  })
})
