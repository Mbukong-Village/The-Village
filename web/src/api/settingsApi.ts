import type { SettingsApi } from '@village/client/api/settingsApi'
import { stubSettingsApi } from '@village/client/api/stubSettingsApi'

export type { SettingsApi }

// The stub everywhere until the API has settings.
export const settingsApi: SettingsApi = stubSettingsApi
