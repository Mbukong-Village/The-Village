import type { FamilyApi } from '@village/client/api/familyApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubFamilyApi } from '@village/client/api/stubFamilyApi'

export type { FamilyApi }

// The real API everywhere except the page tests, which use the in-browser stub.
export const familyApi: FamilyApi = import.meta.env.MODE === 'test' ? stubFamilyApi : createApiClient(apiBaseUrl)
