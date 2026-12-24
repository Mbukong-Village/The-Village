import { describe, expect, it } from 'vitest'
import { createLocalSettingsApi } from '@village/client/api/stubSettingsApi'
import { ApiError } from '@village/client/api/types'

describe('Settings kept in the browser', () => {
  it('keeps each account its own settings, on by default', async () => {
    let who: string | undefined = 'parent-a'
    const api = createLocalSettingsApi(async () => who)
    expect(await api.getSettings()).toEqual({ breakReminders: true })
    await api.updateSettings({ breakReminders: false })
    expect(await api.getSettings()).toEqual({ breakReminders: false })

    who = 'parent-b'
    expect(await api.getSettings()).toEqual({ breakReminders: true })
  })

  it('refuses when no one is signed in', async () => {
    const api = createLocalSettingsApi(async () => undefined)
    await expect(api.getSettings()).rejects.toBeInstanceOf(ApiError)
  })
})
