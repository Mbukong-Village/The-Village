import { ApiError } from './types'
import { Upload, type DetailedError, type HttpStack } from 'tus-js-client'

/*
 * Sends a video file straight to the video service with the one-time permission the API gave
 * (startUpload): Bunny Stream's tus endpoint in production, the API's own stand-in in development
 * (/api/v1/dev/tusupload). tus sends the file in parts and, if the connection drops, asks how much
 * arrived and carries on from there (within this visit: nothing is kept for after a reload).
 * No cookies go with it: the signed headers are the permission. Neither the file name nor the
 * title is sent: the video service only ever sees our video id.
 */

export type UploadFailure = 'network' | 'cancelled' | 'expired' | 'tooLarge' | 'refused'

export class UploadError extends Error {
  readonly kind: UploadFailure
  constructor(kind: UploadFailure) {
    super(`Upload failed: ${kind}`)
    this.kind = kind
  }
}

/** Where and how to send the file: the upload part of the API's startUpload answer. */
export interface UploadTarget {
  uploadUrl: string
  protocol: string
  uploadHeaders: Record<string, string>
}

/** Parts of 50 MB: a dropped connection loses at most one part. */
export const CHUNK_BYTES = 50 * 1024 * 1024
const RETRY_DELAYS_MS = [0, 3000, 10000]

/** HTTP status → what went wrong; no answer at all is a network failure. */
export function uploadFailure(status: number | undefined): UploadFailure {
  if (!status) return 'network'
  if (status === 413) return 'tooLarge'
  if (status === 401 || status === 403 || status === 410) return 'expired'
  return 'refused'
}

export function uploadFile(
  target: UploadTarget, file: Blob, onProgress: (sent: number, total: number) => void, signal?: AbortSignal,
  options: { httpStack?: HttpStack; retryDelays?: number[] } = {},
): Promise<void> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(new UploadError('cancelled'))
    if (target.protocol !== 'tus') return reject(new UploadError('refused'))
    let settled = false
    const done = (error?: UploadError) => {
      if (settled) return
      settled = true
      signal?.removeEventListener('abort', abort)
      if (error) reject(error)
      else resolve()
    }
    const upload = new Upload(file, {
      endpoint: target.uploadUrl,
      headers: target.uploadHeaders,
      metadata: { filetype: file.type, title: target.uploadHeaders.VideoId ?? 'video' },
      chunkSize: CHUNK_BYTES,
      retryDelays: options.retryDelays ?? RETRY_DELAYS_MS,
      storeFingerprintForResuming: false,
      ...(options.httpStack ? { httpStack: options.httpStack } : {}),
      onProgress: (sent, total) => onProgress(sent, total),
      onSuccess: () => { onProgress(file.size, file.size); done() },
      onError: (err) => done(new UploadError(uploadFailure((err as DetailedError).originalResponse?.getStatus()))),
    })
    const abort = () => { void upload.abort(); done(new UploadError('cancelled')) }
    signal?.addEventListener('abort', abort, { once: true })
    upload.start()
  })
}

/*
 * Sends a picture to the API (POST /api/v1/images) with the sign-in cookie: the body is the file itself
 * with its type as Content-Type (not a form). XMLHttpRequest for upload progress. Resolves with the
 * API's JSON; rejects with ApiError from its problem+json, or ApiError(0, 'network' | 'cancelled').
 */
export function sendImage<T>(
  url: string, file: File, onProgress?: (sent: number, total: number) => void, signal?: AbortSignal,
  makeRequest: () => XMLHttpRequest = () => new XMLHttpRequest(),
): Promise<T> {
  return new Promise((resolve, reject) => {
    if (signal?.aborted) return reject(new ApiError(0, 'cancelled'))
    const xhr = makeRequest()
    const abort = () => xhr.abort()
    signal?.addEventListener('abort', abort, { once: true })
    const done = (fn: () => void) => { signal?.removeEventListener('abort', abort); fn() }

    xhr.upload.onprogress = (e) => { if (e.lengthComputable) onProgress?.(e.loaded, e.total) }
    xhr.onload = () => done(() => {
      let body: Record<string, unknown> = {}
      try { body = xhr.responseText ? JSON.parse(xhr.responseText) as Record<string, unknown> : {} } catch { /* keep empty */ }
      if (xhr.status >= 200 && xhr.status < 300) return resolve(body as T)
      const { title, detail, type: _t, status: _s, instance: _i, traceId: _tr, errors: _e, ...extras } = body
      reject(new ApiError(xhr.status, typeof title === 'string' ? title : `http_${xhr.status}`,
        typeof detail === 'string' ? detail : undefined, {}, extras))
    })
    xhr.onerror = () => done(() => reject(new ApiError(0, 'network')))
    xhr.ontimeout = () => done(() => reject(new ApiError(0, 'network')))
    xhr.onabort = () => done(() => reject(new ApiError(0, 'cancelled')))

    xhr.open('POST', url)
    xhr.withCredentials = true
    xhr.setRequestHeader('Content-Type', file.type || 'application/octet-stream')
    xhr.send(file)
  })
}
