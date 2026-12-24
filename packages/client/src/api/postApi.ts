import type { Comment, CommentLike, CommentPage, HouseRules, Post, PostImage, PostLike, PostPage, PostRequest, ReportReason } from './types'

// Everything the web app needs for community posts. Members only. Methods reject with ApiError whose
// title is the code:
// 400 BodyEmpty / BodyTooLong; 403 NotAMember (extras.communityId), NotAuthor, AccountSuspended,
// EmailUnverified, HouseRulesNotAccepted, CommunityArchived, CannotBlockSelf; 404 PostNotFound,
// CommentNotFound, CommunityNotFound; 409 HouseRulesOutdated, PostLocked, PostAwaitingReview,
// CommentAwaitingReview; 422 ContentBlocked, PersonalDetailsWarning (extras.personalDetails);
// 429 RateLimited (extras.retryAfterSeconds). Pictures: 400 TooManyImages, ImagesNotDeclared, ImageNotAvailable.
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
  /**
   * Uploads one picture (JPEG, PNG or WebP, up to 10 MB) for a post or comment being written; the server
   * removes hidden details such as location. Rejects with ApiError: 415 TypeNotAllowed, 400 NotAnImage /
   * ImageEmpty, 413 ImageTooLarge / TooManyPixels, 429 RateLimited, 503 StoreUnavailable, 0 network,
   * 0 cancelled (signal), and the posting codes (HouseRulesNotAccepted, ...).
   */
  uploadImage(file: File, onProgress?: (sent: number, total: number) => void, signal?: AbortSignal): Promise<PostImage>
  houseRules(): Promise<HouseRules>
  acceptHouseRules(version: number): Promise<HouseRules>
}
