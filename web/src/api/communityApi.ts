import type { Community, CommunityPage, CommunityQuery } from './types'
import { createApiClient } from './apiClient'
import { apiBaseUrl } from './authApi'
import { stubCommunityApi } from './stubCommunityApi'

// Everything the web app needs from the communities API (signed-in Parents, Mentors and
// Specialists; the last two see Topic communities only). Methods reject with ApiError:
// 400 with field errors (q, kind, ageRange), 403 without a community role,
// 404 community_not_found (also for archived ones), 409 age_mismatch, 429 when joining too fast.
export interface CommunityApi {
  browseCommunities(query: CommunityQuery): Promise<CommunityPage>
  myCommunities(): Promise<Community[]>
  suggestedCommunities(): Promise<Community[]>
  getCommunity(id: string): Promise<Community>
  /** Joining twice is fine; returns the community as it is now. */
  joinCommunity(id: string): Promise<Community>
  /** Leaving what you're not in is fine; for Monthly it also opts out. */
  leaveCommunity(id: string): Promise<Community>
}

// The real API everywhere except the page tests, which use the in-browser stub.
export const communityApi: CommunityApi =
  import.meta.env.MODE === 'test' ? stubCommunityApi : createApiClient(apiBaseUrl)
