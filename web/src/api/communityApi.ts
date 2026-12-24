import type { CommunityApi } from '@village/client/api/communityApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'

export type { CommunityApi }

// The real API everywhere except the page tests, which use the in-browser stub.
export const communityApi: CommunityApi =
  import.meta.env.MODE === 'test' ? stubCommunityApi : createApiClient(apiBaseUrl)
