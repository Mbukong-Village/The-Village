import type { ModerationApi } from '@village/client/api/moderationApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubModerationApi } from '@village/client/api/stubPostApi'

export type { ModerationApi }

export const moderationApi: ModerationApi =
  import.meta.env.MODE === 'test' ? stubModerationApi : createApiClient(apiBaseUrl)
