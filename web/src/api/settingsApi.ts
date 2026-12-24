import type { SettingsApi } from '@village/client/api/settingsApi'
import { createLocalSettingsApi, stubSettingsApi } from '@village/client/api/stubSettingsApi'
import { authApi } from './authApi'

export type { SettingsApi }

// Kept in this browser, per signed-in account, until the API has GET / PUT /users/me/settings.
// The page tests use the stub's signed-in user; everywhere else it's the real one.
export const settingsApi: SettingsApi = import.meta.env.MODE === 'test'
  ? stubSettingsApi
  : createLocalSettingsApi(async () => (await authApi.getMe())?.id)
