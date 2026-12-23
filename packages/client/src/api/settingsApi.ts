import type { UserSettings } from './types'

// Per-account settings (GET / PUT /users/me/settings, not built in the API yet).
export interface SettingsApi {
  getSettings(): Promise<UserSettings>
  /** Changes only the settings given; returns them all. */
  updateSettings(change: Partial<UserSettings>): Promise<UserSettings>
}
