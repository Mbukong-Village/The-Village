/*
 * Sends a video file straight to the video service's one-time upload address (Cloudflare Stream in
 * production, the API's local stand-in in development): one multipart POST with the field "file",
 * as Cloudflare's direct upload takes it. XMLHttpRequest, not fetch, because only it reports upload
 * progress. No cookies go with it: the address itself is the permission.
 */

export type UploadFailure = 'network' | 'cancelled' | 'expired' | 'tooLarge' | 'refused'

export class UploadError extends Error {
  readonly kind: UploadFailure
  constructor(kind: UploadFailure) {
    super(`Upload failed: ${kind}`)
    this.kind = kind
  }
}

export function uploadFile(
  url: string, file: Blob, onProgress: (sent: number, total: number) => void, signal?: AbortSignal,
  makeRequest: () => XMLHttpRequest = () => new XMLHttpRequest(),
): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(new UploadError('cancelled'))
    const xhr = makeRequest()
    const abort = () => xhr.abort()
    signal?.addEventListener('abort', abort, { once: true })
    const done = (error?: UploadError) => {
      signal?.removeEventListener('abort', abort)
      if (error) reject(error)
      else resolve()
    }

    xhr.upload.onprogress = (e) => { if (e.lengthComputable) onProgress(e.loaded, e.total) }
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) {
        onProgress(file.size, file.size)
        return done()
      }
      done(new UploadError(xhr.status === 413 ? 'tooLarge' : xhr.status === 410 || xhr.status === 403 ? 'expired' : 'refused'))
    }
    xhr.onerror = () => done(new UploadError('network'))
    xhr.ontimeout = () => done(new UploadError('network'))
    xhr.onabort = () => done(new UploadError('cancelled'))

    const form = new FormData()
    form.append('file', file)
    xhr.open('POST', url)
    xhr.withCredentials = false
    xhr.send(form)
  })
}
