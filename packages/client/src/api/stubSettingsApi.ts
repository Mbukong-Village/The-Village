import type { SettingsApi } from './settingsApi'
import { ApiError, type UserSettings } from './types'
import { stubSignedInUser } from './stubAuthApi'
import { stubStorage } from './stubStorage'

// Settings kept per account in this browser's storage until the API has GET / PUT /users/me/settings.
const KEY = 'village.stub-settings'
const DEFAULTS: UserSettings = { breakReminders: true }

const load = (): Record<string, Partial<UserSettings>> => JSON.parse(stubStorage().getItem(KEY) ?? '{}') as Record<string, Partial<UserSettings>>

/** Settings in this browser for whoever `currentUserId` says is signed in (401 when no one is). */
export function createLocalSettingsApi(currentUserId: () => Promise<string | undefined>): SettingsApi {
  async function userId(): Promise<string> {
    const id = await currentUserId()
    if (!id) throw new ApiError(401, 'unauthorized')
    return id
  }
  return {
    async getSettings() {
      return { ...DEFAULTS, ...load()[await userId()] }
    },
    async updateSettings(change) {
      const id = await userId()
      const all = load()
      all[id] = { ...all[id], ...change }
      stubStorage().setItem(KEY, JSON.stringify(all))
      return { ...DEFAULTS, ...all[id] }
    },
  }
}

// The tests' version: the account signed in to the in-browser stub.
export const stubSettingsApi: SettingsApi = createLocalSettingsApi(async () => stubSignedInUser()?.id)
