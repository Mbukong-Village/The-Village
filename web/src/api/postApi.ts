import type { Comment, CommentLike, CommentPage, HouseRules, Post, PostLike, PostPage, PostRequest, ReportReason } from './types'
import { createApiClient } from './apiClient'
import { apiBaseUrl } from './authApi'
import { stubPostApi } from './stubPostApi'

// Everything the web app needs for community posts. Members only. Methods reject with ApiError whose
// title is the code:
// 400 BodyEmpty / BodyTooLong; 403 NotAMember (extras.communityId), NotAuthor, AccountSuspended,
// EmailUnverified, HouseRulesNotAccepted, CommunityArchived, CannotBlockSelf; 404 PostNotFound,
// CommentNotFound, CommunityNotFound; 409 HouseRulesOutdated, PostLocked, PostAwaitingReview,
// CommentAwaitingReview; 422 ContentBlocked, PersonalDetailsWarning (extras.personalDetails);
// 429 RateLimited (extras.retryAfterSeconds).
// Commenting and liking need the same as posting (active, verified, house rules accepted).
export interface PostApi {
  /** Newest first, 20 at a time; pass nextCursor for the next page. */
  postFeed(communityId: string, cursor?: string | null): Promise<PostPage>
  getPost(id: string): Promise<Post>
  /** A flagged post comes back with isPending: it waits for review and only its author sees it. */
  createPost(communityId: string, request: PostRequest): Promise<Post>
  editPost(id: string, request: PostRequest): Promise<Post>
  deletePost(id: string): Promise<void>
  /** Reporting twice is fine. */
  reportPost(id: string, reason: ReportReason, note?: string): Promise<void>
  /** Blocks the post's author: from then on neither sees the other's posts. */
  blockAuthor(postId: string): Promise<void>
  /** Oldest first, 50 at a time. */
  comments(postId: string, cursor?: string | null): Promise<CommentPage>
  /** 1–1000 characters, screened like posts. Not on locked posts or posts awaiting review. */
  addComment(postId: string, request: PostRequest): Promise<Comment>
  editComment(id: string, request: PostRequest): Promise<Comment>
  deleteComment(id: string): Promise<void>
  /** Liking twice, or unliking what you don't like, changes nothing. */
  likePost(id: string): Promise<PostLike>
  unlikePost(id: string): Promise<PostLike>
  likeComment(id: string): Promise<CommentLike>
  unlikeComment(id: string): Promise<CommentLike>
  reportComment(id: string, reason: ReportReason, note?: string): Promise<void>
  /** Blocks the comment's author, as blockAuthor does for a post's. */
  blockCommentAuthor(commentId: string): Promise<void>
  houseRules(): Promise<HouseRules>
  acceptHouseRules(version: number): Promise<HouseRules>
}

// The real API everywhere except the page tests, which use the in-browser stub. The API has the feed
// and post endpoints so far; comments, likes, reporting, blocking and house rules come next (SPEC.md
// Sprint 4). Comment likes aren't in the API at all yet.
export const postApi: PostApi = import.meta.env.MODE === 'test' ? stubPostApi : createApiClient(apiBaseUrl)
