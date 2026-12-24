import type { VideoApi } from './videoApi'
import { stubDisplayNameOf, stubSignedInUser } from './stubAuthApi'
import { ApiError, type StartUploadRequest, type Video, type VideoFailure } from './types'
import { UploadError, type UploadFailure } from './uploadFile'
import { cleanText, screen, textLength } from '../lib/postRules'
import { VIDEO_DESCRIPTION_MAX, VIDEO_MAX_BYTES, VIDEO_TITLE_MAX, canUploadVideos, checkVideoFile } from '../lib/videoRules'
import { stubDelay, stubStorage } from './stubStorage'
import { stubCommunityAccess } from './stubCommunityApi'
import { stubRegisterPersonalData } from './stubPersonalData'

/*
 * In-browser stand-in for the videos API, used by the page tests. Same rules and error codes as
 * api/Api/Videos (VideoService, VideoRules) and api/Api/Endpoints/VideoEndpoints.cs; kept in
 * localStorage. Nothing is really uploaded: sendFile reports progress in quarters. Processing never
 * finishes on its own: a test calls stubFinishProcessing, as the provider's callback would.
 * stubVideoControls makes the next upload fail, or the video service unavailable.
 */

interface StubVideo {
  id: string
  ownerId: string
  communityId: string
  title: string
  description: string | null
  status: Video['status']
  failureCode: VideoFailure | null
  createdAt: string
  fileReceived: boolean
  rejectionReason: string | null
}

const KEY = 'village.stub-videos-v1'
const UPLOADS_PER_DAY = 5
const DELAY_MS = stubDelay(400)
const wait = (ms = DELAY_MS) => new Promise((r) => setTimeout(r, ms))

export const stubVideoControls: { nextSendFails?: UploadFailure; serviceDown?: boolean } = {}

const load = (): StubVideo[] => JSON.parse(stubStorage().getItem(KEY) ?? '[]') as StubVideo[]
const save = (videos: StubVideo[]) => stubStorage().setItem(KEY, JSON.stringify(videos))

// Deleting an account removes its videos; export lists them.
stubRegisterPersonalData('videos', {
  export: (userId) => load().filter((v) => v.ownerId === userId).map(({ id, title, description, status, createdAt }) => ({ id, title, description, status, createdAt })),
  remove: (userId) => save(load().filter((v) => v.ownerId !== userId)),
})

const problem = (status: number, title: string, extras: Record<string, unknown> = {}) => new ApiError(status, title, title, {}, extras)

function signedIn() {
  const me = stubSignedInUser()
  if (!me) throw new ApiError(401, 'http_401')
  return me
}

function view(v: StubVideo, userId: string): Video {
  const mine = v.ownerId === userId
  const ready = v.status === 'pendingReview' || v.status === 'published' || v.status === 'rejected'
  return {
    id: v.id, title: v.title, description: v.description, status: v.status, failureCode: mine ? v.failureCode : null,
    thumbnailUrl: ready ? `/stub-thumbnails/${v.id}.jpg` : null, durationSeconds: ready ? 30 : null, createdAt: v.createdAt,
    isMine: mine, rejectionReason: mine ? v.rejectionReason : null, author: { displayName: stubDisplayNameOf(v.ownerId) ?? 'Village member' },
  }
}

function own(id: string, userId: string): StubVideo {
  const v = load().find((x) => x.id === id && x.ownerId === userId)
  if (!v) throw problem(404, 'VideoNotFound')
  return v
}

function update(id: string, change: Partial<StubVideo>) {
  save(load().map((v) => (v.id === id ? { ...v, ...change } : v)))
}

/** Plays the provider's "processing finished" callback: ready (to review) or failed with a reason. Repeats change nothing. */
export function stubFinishProcessing(id: string, failure?: VideoFailure) {
  const v = load().find((x) => x.id === id)
  if (!v || !['awaitingUpload', 'uploaded', 'processing'].includes(v.status)) return
  update(id, failure ? { status: 'failed', failureCode: failure } : { status: 'pendingReview' })
}

export const stubVideos = () => load()

export const stubVideoApi: VideoApi = {
  async startUpload(req: StartUploadRequest) {
    await wait()
    const me = signedIn()
    if (!canUploadVideos(me)) throw problem(403, 'NotACreator')
    if (!req.confirmedRights) throw problem(400, 'RightsNotConfirmed')
    // As the API: the community must exist and not be archived, and the uploader must have joined it.
    const access = stubCommunityAccess(req.communityId)
    if (!access.visible || access.archived) throw problem(404, 'CommunityNotFound')
    if (!access.member) throw problem(403, 'NotAMember', { communityId: req.communityId })
    const fileProblem = checkVideoFile({ name: req.fileName, type: req.contentType, size: req.sizeBytes })
    if (fileProblem) throw problem(400, fileProblem === 'type' ? 'VideoTypeNotAllowed' : fileProblem === 'empty' ? 'VideoEmpty' : 'VideoTooLarge')
    const title = cleanText(req.title ?? '')
    if (textLength(title) === 0) throw problem(400, 'TitleEmpty')
    if (textLength(title) > VIDEO_TITLE_MAX) throw problem(400, 'TitleTooLong')
    const description = cleanText(req.description ?? '') || null
    if (description && textLength(description) > VIDEO_DESCRIPTION_MAX) throw problem(400, 'DescriptionTooLong')
    const { verdict, personalDetails } = screen(description ? `${title}\n\n${description}` : title)
    if (verdict === 'blocked') throw problem(422, 'ContentBlocked')
    if (personalDetails.length > 0 && !req.confirmed) throw problem(422, 'PersonalDetailsWarning', { personalDetails })

    const dayAgo = Date.now() - 24 * 3600 * 1000
    const today = load().filter((v) => v.ownerId === me.id && Date.parse(v.createdAt) > dayAgo)
      .sort((a, b) => a.createdAt.localeCompare(b.createdAt))
    if (today.length >= UPLOADS_PER_DAY)
      throw problem(429, 'RateLimited', { retryAfterSeconds: Math.ceil((Date.parse(today[0].createdAt) + 24 * 3600 * 1000 - Date.now()) / 1000) })
    if (stubVideoControls.serviceDown) throw problem(502, 'VideoServiceUnavailable')

    const video: StubVideo = {
      id: crypto.randomUUID(), ownerId: me.id, communityId: req.communityId, title, description, status: 'awaitingUpload', failureCode: null,
      createdAt: new Date().toISOString(), fileReceived: false, rejectionReason: null,
    }
    save([...load(), video])
    return { video: view(video, me.id), uploadUrl: 'https://upload.stub.test/tusupload', protocol: 'tus',
      uploadHeaders: { VideoId: video.id, AuthorizationSignature: 'stub', AuthorizationExpire: '0', LibraryId: '0' }, uploadExpiresAt: new Date(Date.now() + 3600_000).toISOString() }
  },

  async sendFile(target, file, onProgress, signal) {
    const id = target.uploadHeaders.VideoId
    const failure = stubVideoControls.nextSendFails
    stubVideoControls.nextSendFails = undefined
    const total = file.size
    for (const quarter of [1, 2, 3]) {
      if (signal?.aborted) throw new UploadError('cancelled')
      await wait(5)
      if (failure && quarter === 2) throw new UploadError(failure)
      onProgress(Math.round((total * quarter) / 4), total)
    }
    if (signal?.aborted) throw new UploadError('cancelled')
    if (total > VIDEO_MAX_BYTES) throw new UploadError('tooLarge')
    onProgress(total, total)
    update(id, { fileReceived: true })
  },

  async finishUpload(id) {
    await wait()
    const me = signedIn()
    const v = own(id, me.id)
    if (v.status === 'awaitingUpload' || v.status === 'uploaded') {
      if (!v.fileReceived) throw problem(409, 'UploadNotReceived')
      update(id, { status: 'processing' })
    }
    return view(own(id, me.id), me.id)
  },

  async getVideo(id) {
    await wait()
    const me = signedIn()
    const v = load().find((x) => x.id === id)
    if (!v || (v.ownerId !== me.id && v.status !== 'published')) throw problem(404, 'VideoNotFound')
    return view(v, me.id)
  },

  async deleteVideo(id) {
    await wait()
    const me = signedIn()
    own(id, me.id)
    save(load().filter((v) => v.id !== id))
  },
}
