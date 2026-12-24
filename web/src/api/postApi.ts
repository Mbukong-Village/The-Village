import type { PostApi } from '@village/client/api/postApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubPostApi } from '@village/client/api/stubPostApi'

export type { PostApi }

// The real API everywhere except the page tests, which use the in-browser stub. The API has the feed
// and post endpoints so far; comments, likes, reporting, blocking and house rules come next (SPEC.md
// Sprint 4). Comment likes aren't in the API at all yet.
export const postApi: PostApi = import.meta.env.MODE === 'test' ? stubPostApi : createApiClient(apiBaseUrl)
