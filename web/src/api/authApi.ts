import type { AuthApi } from '@village/client/api/authApi'
import { createApiClient } from '@village/client/api/apiClient'
import { stubAuthApi } from '@village/client/api/stubAuthApi'

export type { AuthApi }

// Empty (the default): /api on this site. The API serves the built web app (DECISIONS.md 8).
export const apiBaseUrl = import.meta.env.VITE_API_BASE_URL ?? ''

// The real API everywhere except the page tests, which use the in-browser stub.
export const authApi: AuthApi = import.meta.env.MODE === 'test' ? stubAuthApi : createApiClient(apiBaseUrl)
