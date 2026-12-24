import type { StartUploadRequest, Video, VideoUploadStart } from './types'
import type { UploadTarget } from './uploadFile'

// Videos (SPEC.md Sprint 5). Methods reject with ApiError whose title is the code:
// 400 TitleEmpty, TitleTooLong, DescriptionTooLong, VideoTypeNotAllowed, VideoEmpty, VideoTooLarge,
// RightsNotConfirmed; 403 NotACreator, AccountSuspended, EmailUnverified, HouseRulesNotAccepted;
// 404 VideoNotFound; 409 UploadNotReceived; 422 ContentBlocked, PersonalDetailsWarning
// (extras.personalDetails); 429 RateLimited (extras.retryAfterSeconds); 502 VideoServiceUnavailable.
// sendFile rejects with UploadError (network, cancelled, expired, tooLarge, refused).
export interface VideoApi {
  /** A one-time upload address; the video starts as awaitingUpload. Rate-limited per day. */
  startUpload(request: StartUploadRequest): Promise<VideoUploadStart>
  /** Sends the file to the upload address, reporting bytes sent. Abort with the signal. */
  sendFile(target: UploadTarget, file: File, onProgress: (sent: number, total: number) => void, signal?: AbortSignal): Promise<void>
  /** "The upload finished": 409 UploadNotReceived if the video service has no file. Harmless to repeat. */
  finishUpload(id: string): Promise<Video>
  getVideo(id: string): Promise<Video>
  deleteVideo(id: string): Promise<void>
}
