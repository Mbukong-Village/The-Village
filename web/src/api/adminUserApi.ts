import type { AdminUserApi } from '@village/client/api/adminUserApi'
import { createApiClient } from '@village/client/api/apiClient'
import { apiBaseUrl } from './authApi'
import { stubAdminUserApi } from '@village/client/api/stubAuthApi'

export type { AdminUserApi }

export const adminUserApi: AdminUserApi =
  import.meta.env.MODE === 'test' ? stubAdminUserApi : createApiClient(apiBaseUrl)
