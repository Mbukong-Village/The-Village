import { describe, expect, it, vi } from 'vitest'
import type { HttpStack } from 'tus-js-client'
import { CHUNK_BYTES, UploadError, uploadFailure, uploadFile, type UploadTarget } from '@village/client/api/uploadFile'
import { VIDEO_MAX_BYTES, checkVideoFile, videoContentType } from '@village/client/lib/videoRules'
import { announcedPercent, uploadLimitText } from '@village/client/lib/videoText'

// A stand-in tus server (what Bunny's /tusupload does): POST makes an upload and answers with its
// Location, HEAD says how much arrived, PATCH adds a part at the right offset. Every request is recorded.
interface Sent { method: string; url: string; headers: Record<string, string>; size: number }
function tusServer(opts: { createStatus?: number; dropPatches?: number; patchStatus?: number } = {}) {
  const sent: Sent[] = []
  let offset = 0
  let length = 0
  let drops = opts.dropPatches ?? 0
  const stack: HttpStack = {
    getName: () => 'test',
    createRequest(method, url) {
      const headers: Record<string, string> = {}
      return {
        getMethod: () => method, getURL: () => url,
        setHeader: (k, v) => { headers[k] = v }, getHeader: (k) => headers[k],
        setProgressHandler: () => {},
        abort: async () => {},
        getUnderlyingObject: () => null,
        async send(body?: Blob) {
          const size = body ? body.size : 0
          sent.push({ method, url, headers: { ...headers }, size })
          const reply = (status: number, out: Record<string, string> = {}) => ({
            getStatus: () => status, getHeader: (k: string) => out[k], getBody: () => '', getUnderlyingObject: () => null,
          })
          if (method === 'POST') {
            if (opts.createStatus) return reply(opts.createStatus)
            length = Number(headers['Upload-Length'])
            return reply(201, { Location: 'https://upload.test/files/1' })
          }
          if (method === 'HEAD') return reply(200, { 'Upload-Offset': String(offset), 'Upload-Length': String(length) })
          if (opts.patchStatus) return reply(opts.patchStatus)
          if (drops > 0) { drops--; throw new Error('connection dropped') }
          if (Number(headers['Upload-Offset']) !== offset) return reply(409)
          offset += size
          return reply(204, { 'Upload-Offset': String(offset) })
        },
      }
    },
  }
  return { stack, sent, received: () => offset }
}

const TARGET: UploadTarget = {
  uploadUrl: 'https://upload.test/tusupload', protocol: 'tus',
  uploadHeaders: { AuthorizationSignature: 'sig', AuthorizationExpire: '99', VideoId: 'vid-1', LibraryId: '7' },
}

function start(server = tusServer(), signal?: AbortSignal, size = 8) {
  const progress = vi.fn()
  const file = new File(['x'.repeat(size)], 'my-baby.mp4', { type: 'video/mp4' })
  const done = uploadFile(TARGET, file, progress, signal, { httpStack: server.stack, retryDelays: [0, 0] })
  return { server, progress, file, done }
}

describe('uploadFile (tus)', () => {
  it('creates the upload with the signed headers, sends the file, and reports progress', async () => {
    const { server, progress, file, done } = start()
    await done
    const [create, patch] = server.sent
    expect(create).toMatchObject({ method: 'POST', url: TARGET.uploadUrl })
    expect(create.headers).toMatchObject({ ...TARGET.uploadHeaders, 'Upload-Length': '8', 'Tus-Resumable': '1.0.0' })
    expect(patch).toMatchObject({ method: 'PATCH', url: 'https://upload.test/files/1', size: 8 })
    expect(server.received()).toBe(8)
    expect(progress).toHaveBeenLastCalledWith(file.size, file.size)
  })

  it("never sends the file's name: only its type and our video id", async () => {
    const { server, done } = start()
    await done
    const metadata = server.sent[0].headers['Upload-Metadata']
    const decoded = Object.fromEntries(metadata.split(',').map((p) => { const [k, v] = p.split(' '); return [k, atob(v)] }))
    expect(decoded).toEqual({ filetype: 'video/mp4', title: 'vid-1' })
    expect(JSON.stringify(server.sent)).not.toContain('my-baby')
  })

  it('carries on from where it stopped after a dropped connection', async () => {
    const { server, done } = start(tusServer({ dropPatches: 1 }))
    await done
    expect(server.sent.map((s) => s.method)).toEqual(['POST', 'PATCH', 'HEAD', 'PATCH'])
    expect(server.received()).toBe(8)
  })

  it('sends a large file in 50 MB parts', () => {
    expect(CHUNK_BYTES).toBe(50 * 1024 * 1024)
  })

  it.each([
    [413, 'tooLarge'],
    [410, 'expired'],
    [403, 'expired'],
    [401, 'expired'],
    [400, 'refused'],
  ])('turns HTTP %i from the video service into %s', async (status, kind) => {
    await expect(start(tusServer({ createStatus: status })).done).rejects.toMatchObject({ kind })
  })

  it('gives up after the retries when the connection keeps dropping', async () => {
    await expect(start(tusServer({ dropPatches: 10 })).done).rejects.toMatchObject({ kind: 'network' })
  })

  it('maps statuses the same way everywhere', () => {
    expect([uploadFailure(undefined), uploadFailure(0), uploadFailure(500)]).toEqual(['network', 'network', 'refused'])
  })

  it('refuses an upload method it does not know', async () => {
    const server = tusServer()
    await expect(uploadFile({ ...TARGET, protocol: 'post' }, new Blob(['a']), vi.fn(), undefined, { httpStack: server.stack }))
      .rejects.toMatchObject({ kind: 'refused' })
    expect(server.sent).toHaveLength(0)
  })

  it('stops when the signal aborts, and never starts when already aborted', async () => {
    const controller = new AbortController()
    const { done } = start(tusServer(), controller.signal)
    controller.abort()
    await expect(done).rejects.toEqual(new UploadError('cancelled'))

    const server = tusServer()
    await expect(uploadFile(TARGET, new Blob(['a']), vi.fn(), controller.signal, { httpStack: server.stack }))
      .rejects.toMatchObject({ kind: 'cancelled' })
    expect(server.sent).toHaveLength(0)
  })
})

describe('video rules', () => {
  it('takes MP4, MOV and WebM, matching the name to the type (or an empty type)', () => {
    expect(videoContentType({ name: 'a.mp4', type: 'video/mp4' })).toBe('video/mp4')
    expect(videoContentType({ name: 'A.MOV', type: '' })).toBe('video/quicktime')
    expect(videoContentType({ name: 'a.webm', type: 'video/webm' })).toBe('video/webm')
    expect(videoContentType({ name: 'a.mp4', type: 'video/webm' })).toBeUndefined()
    expect(videoContentType({ name: 'a.avi', type: 'video/x-msvideo' })).toBeUndefined()
    expect(videoContentType({ name: 'mp4', type: 'video/mp4' })).toBeUndefined()
  })

  it('checks the size up to 200 MB', () => {
    expect(checkVideoFile({ name: 'a.mp4', type: 'video/mp4', size: VIDEO_MAX_BYTES })).toBeUndefined()
    expect(checkVideoFile({ name: 'a.mp4', type: 'video/mp4', size: VIDEO_MAX_BYTES + 1 })).toBe('tooLarge')
    expect(checkVideoFile({ name: 'a.mp4', type: 'video/mp4', size: 0 })).toBe('empty')
  })

  it('words the limit and the announced progress', () => {
    expect(uploadLimitText(3 * 3600 - 10)).toBe('You can upload 5 videos a day. Try again in about 3 hours.')
    expect(uploadLimitText(undefined)).toBe('You can upload 5 videos a day. Try again tomorrow.')
    expect([0, 9, 10, 47, 99, 100].map(announcedPercent)).toEqual([0, 0, 10, 40, 90, 100])
  })
})
