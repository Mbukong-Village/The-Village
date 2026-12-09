import type { Post, ReviewDecision, ReviewQueue } from './types'
import { createApiClient } from './apiClient'
import { apiBaseUrl } from './authApi'
import { stubModerationApi } from './stubPostApi'

// The team's tools. Methods reject with ApiError (title = code): 403 NotModerator (or forbidden),
// CannotReviewOwn; 404 PostNotFound, CommunityNotFound; 409 NotAwaitingReview, ChangedDuringReview
// (the writer edited it: load the queue again); 400 ReasonTooLong, BodyEmpty, BodyTooLong.
export interface ModerationApi {
  /** Moderators and Admins: posts waiting for review, oldest first, 20 at a time. */
  reviewQueue(cursor?: string | null): Promise<ReviewQueue>
  /** submittedAt: as the queue gave it, so an edit made meanwhile isn't approved unseen. */
  approvePost(id: string, submittedAt: string): Promise<ReviewDecision>
  /** The reason (optional, up to 500 characters) is shown only to the writer. */
  rejectPost(id: string, submittedAt: string, reason?: string): Promise<ReviewDecision>
  /** Admins: publish at once as "Community Team" in any active community. */
  publishTeamPost(communityId: string, body: string): Promise<Post>
}

export const moderationApi: ModerationApi =
  import.meta.env.MODE === 'test' ? stubModerationApi : createApiClient(apiBaseUrl)
