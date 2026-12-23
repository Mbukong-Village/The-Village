import { createRequest } from './apiClient'
import type { FeedPage, FeedPlayback, PostRequest, ReportReason, VideoComment, VideoCommentPage, VideoLike } from './types'

// The swipe feed's API (SPEC.md Sprint 5, "The swipe feed (web)"). Methods reject with ApiError whose
// title is the code: 403 NotAMember; 404 VideoNotFound, CommentNotFound; 400 BodyEmpty, BodyTooLong,
// ReasonInvalid, NoteTooLong; 422 ContentBlocked, PersonalDetailsWarning (extras.personalDetails);
// 429 RateLimited (extras.retryAfterSeconds); 502 ServiceUnavailable.
export interface VideoFeedApi {
  /** 10 at a time; pass nextCursor for more. */
  feed(cursor?: string | null): Promise<FeedPage>
  /** A fresh signed HLS link (60 minutes) and the captions, if any. */
  playback(videoId: string): Promise<FeedPlayback>
  /** Liking twice, or unliking what you don't like, changes nothing. */
  like(videoId: string): Promise<VideoLike>
  unlike(videoId: string): Promise<VideoLike>
  /** Oldest first, 50 at a time. */
  comments(videoId: string, cursor?: string | null): Promise<VideoCommentPage>
  /** 1–1000 characters, screened like post comments; a flagged one comes back isPending. */
  addComment(videoId: string, request: PostRequest): Promise<VideoComment>
  /** Reporting twice is fine. */
  report(videoId: string, reason: ReportReason, note?: string): Promise<void>
  /** Blocks the video's creator: from then on neither sees the other's videos, posts or comments. */
  blockCreator(videoId: string): Promise<void>
  /** Hides the video from this person's feed for good; undo puts it back. */
  notInterested(videoId: string): Promise<void>
  undoNotInterested(videoId: string): Promise<void>
}

/** The feed on the API (GET /feed/videos and the video endpoints). */
export function createVideoFeedApi(baseUrl: string, fetchFn?: typeof fetch): VideoFeedApi {
  const request = createRequest(baseUrl, fetchFn)
  const v = (id: string) => `/videos/${encodeURIComponent(id)}`
  const page = (cursor?: string | null) => (cursor ? `?cursor=${encodeURIComponent(cursor)}` : '')
  return {
    feed: (cursor) => request<FeedPage>('GET', `/feed/videos${page(cursor)}`),
    async playback(videoId) {
      const p = await request<{ url: string; expiresAt: string; captions: FeedPlayback['captions'] }>('GET', `${v(videoId)}/playback`)
      return { playlistUrl: p.url, expiresAt: p.expiresAt, captions: p.captions ?? [] }
    },
    like: (videoId) => request<VideoLike>('PUT', `${v(videoId)}/like`),
    unlike: (videoId) => request<VideoLike>('DELETE', `${v(videoId)}/like`),
    comments: (videoId, cursor) => request<VideoCommentPage>('GET', `${v(videoId)}/comments${page(cursor)}`),
    addComment: (videoId, req: PostRequest) => request<VideoComment>('POST', `${v(videoId)}/comments`, req),
    report: (videoId, reason: ReportReason, note?: string) => request('POST', `${v(videoId)}/report`, { reason, note }),
    blockCreator: (videoId) => request('POST', `${v(videoId)}/block-creator`),
    notInterested: (videoId) => request('POST', `${v(videoId)}/not-interested`),
    undoNotInterested: (videoId) => request('DELETE', `${v(videoId)}/not-interested`),
  }
}
