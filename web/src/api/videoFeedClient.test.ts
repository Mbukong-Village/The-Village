import { describe, expect, it, vi } from 'vitest'
import { createVideoFeedApi } from '@village/client/api/videoFeedApi'
import { ApiError } from '@village/client/api/types'

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })

describe('createVideoFeedApi', () => {
  it('pages the feed with the cursor and sends the cookie', async () => {
    const fetchFn = vi.fn<typeof fetch>().mockResolvedValueOnce(json(200, { items: [], nextCursor: null, allCaughtUp: true, joinedNothing: false }))
    const page = await createVideoFeedApi('http://api.test', fetchFn).feed('abc+/=')

    const [url, init] = fetchFn.mock.calls[0]
    expect(url).toBe('http://api.test/api/v1/feed/videos?cursor=abc%2B%2F%3D')
    expect(init).toMatchObject({ method: 'GET', credentials: 'include' })
    expect(page.allCaughtUp).toBe(true)
  })

  it("maps the API's playback url to playlistUrl", async () => {
    const fetchFn = vi.fn<typeof fetch>().mockResolvedValueOnce(json(200, { url: 'https://cdn.test/p.m3u8', expiresAt: '2026-12-24T00:00:00Z', captions: [] }))
    const p = await createVideoFeedApi('http://api.test', fetchFn).playback('v1')

    expect(fetchFn.mock.calls[0][0]).toBe('http://api.test/api/v1/videos/v1/playback')
    expect(p).toEqual({ playlistUrl: 'https://cdn.test/p.m3u8', expiresAt: '2026-12-24T00:00:00Z', captions: [] })
  })

  it('sends not interested, undo and block to their endpoints', async () => {
    const fetchFn = vi.fn<typeof fetch>().mockImplementation(async () => new Response(null, { status: 204 }))
    const api = createVideoFeedApi('http://api.test', fetchFn)
    await api.notInterested('v1')
    await api.undoNotInterested('v1')
    await api.blockCreator('v1')

    expect(fetchFn.mock.calls.map(([url, init]) => `${init!.method} ${url}`)).toEqual([
      'POST http://api.test/api/v1/videos/v1/not-interested',
      'DELETE http://api.test/api/v1/videos/v1/not-interested',
      'POST http://api.test/api/v1/videos/v1/block-creator',
    ])
  })

  it('turns problem responses into ApiError with the code', async () => {
    const fetchFn = vi.fn<typeof fetch>().mockResolvedValueOnce(json(400, { title: 'CursorInvalid' }))
    await expect(createVideoFeedApi('http://api.test', fetchFn).feed('old')).rejects.toMatchObject({ status: 400, title: 'CursorInvalid' })
    expect(ApiError).toBeDefined()
  })
})
