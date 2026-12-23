import { describe, expect, it, vi } from 'vitest'
import { UploadError, uploadFile } from '@village/client/api/uploadFile'
import { VIDEO_MAX_BYTES, checkVideoFile, videoContentType } from '@village/client/lib/videoRules'
import { announcedPercent, uploadLimitText } from '@village/client/lib/videoText'

// A stand-in XMLHttpRequest: records what was sent and lets the test play the browser's events.
class FakeXhr {
  upload: { onprogress: ((e: { lengthComputable: boolean; loaded: number; total: number }) => void) | null } = { onprogress: null }
  onload: (() => void) | null = null
  onerror: (() => void) | null = null
  ontimeout: (() => void) | null = null
  onabort: (() => void) | null = null
  status = 0
  withCredentials = true
  method?: string
  url?: string
  body?: FormData
  open(method: string, url: string) { this.method = method; this.url = url }
  send(body: FormData) { this.body = body }
  abort() { this.onabort?.() }
  finish(status: number) { this.status = status; this.onload?.() }
}

function start(signal?: AbortSignal) {
  const xhr = new FakeXhr()
  const progress = vi.fn()
  const file = new File(['12345678'], 'clip.mp4', { type: 'video/mp4' })
  const done = uploadFile('https://upload.test/abc', file, progress, signal, () => xhr as unknown as XMLHttpRequest)
  return { xhr, progress, file, done }
}

describe('uploadFile', () => {
  it('posts the file as the "file" field, without cookies, and reports progress', async () => {
    const { xhr, progress, file, done } = start()
    expect(xhr).toMatchObject({ method: 'POST', url: 'https://upload.test/abc', withCredentials: false })
    expect(xhr.body!.get('file')).toBeInstanceOf(File)

    xhr.upload.onprogress!({ lengthComputable: true, loaded: 4, total: 8 })
    xhr.finish(200)
    await done
    expect(progress.mock.calls).toEqual([[4, 8], [file.size, file.size]])
  })

  it.each([
    [413, 'tooLarge'],
    [410, 'expired'],
    [403, 'expired'],
    [400, 'refused'],
    [500, 'refused'],
  ])('turns HTTP %i into %s', async (status, kind) => {
    const { xhr, done } = start()
    xhr.finish(status)
    await expect(done).rejects.toMatchObject({ kind })
  })

  it('reports a dropped connection or a timeout as network', async () => {
    const a = start()
    a.xhr.onerror!()
    await expect(a.done).rejects.toMatchObject({ kind: 'network' })
    const b = start()
    b.xhr.ontimeout!()
    await expect(b.done).rejects.toMatchObject({ kind: 'network' })
  })

  it('stops when the signal aborts, and never starts when already aborted', async () => {
    const controller = new AbortController()
    const { done } = start(controller.signal)
    controller.abort()
    await expect(done).rejects.toEqual(new UploadError('cancelled'))

    const makeRequest = vi.fn()
    await expect(uploadFile('https://upload.test/x', new Blob(['a']), vi.fn(), controller.signal, makeRequest))
      .rejects.toMatchObject({ kind: 'cancelled' })
    expect(makeRequest).not.toHaveBeenCalled()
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
