import type { SettingsApi } from './settingsApi'
import { ApiError, type UserSettings } from './types'
import { stubSignedInUser } from './stubAuthApi'
import { stubStorage } from './stubStorage'

// Settings kept per account in localStorage until the API has them.
const KEY = 'village.stub-settings'
const DEFAULTS: UserSettings = { breakReminders: true }

const load = (): Record<string, Partial<UserSettings>> => JSON.parse(stubStorage().getItem(KEY) ?? '{}') as Record<string, Partial<UserSettings>>
function userId(): string {
  const user = stubSignedInUser()
  if (!user) throw new ApiError(401, 'unauthorized')
  return user.id
}

export const stubSettingsApi: SettingsApi = {
  async getSettings() {
    return { ...DEFAULTS, ...load()[userId()] }
  },
  async updateSettings(change) {
    const id = userId()
    const all = load()
    all[id] = { ...all[id], ...change }
    stubStorage().setItem(KEY, JSON.stringify(all))
    return { ...DEFAULTS, ...all[id] }
  },
}
