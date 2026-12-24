import { useState } from 'react'
import { settingsApi } from '../api/settingsApi'
import { Alert } from '../components/Alert'
import { Skeleton } from '../components/Skeleton'
import { Switch } from '../components/Switch'
import { useLoad } from '../lib/useLoad'
import { FEED_TEXT } from '../lib/videoFeedText'
import type { UserSettings } from '@village/client/api/types'

// /settings: per-account settings. For now only the take-a-break reminder (SPEC.md "The swipe feed
// (web)"), kept in this browser until the API has GET / PUT /users/me/settings.
export function SettingsPage() {
  const { data, error, loading, retry } = useLoad('settings', () => settingsApi.getSettings())
  const [saved, setSaved] = useState<UserSettings>()
  const [failed, setFailed] = useState(false)
  const settings = saved ?? data

  async function change(breakReminders: boolean) {
    setFailed(false)
    try {
      setSaved(await settingsApi.updateSettings({ breakReminders }))
    } catch {
      setFailed(true)
    }
  }

  return (
    <section aria-labelledby="settings-title">
      <h1 id="settings-title">Settings</h1>
      {loading && <Skeleton label="Loading your settings…" lines={2} />}
      {error !== undefined && (
        <Alert kind="error">
          We couldn't load your settings. <button type="button" className="link-button" onClick={retry}>Try again</button>
        </Alert>
      )}
      {settings && (
        <>
          <h2>Videos</h2>
          <Switch label={FEED_TEXT.breakSetting} hint={FEED_TEXT.breakSettingHint} checked={settings.breakReminders}
            onChange={(on) => void change(on)} />
          {failed && <Alert kind="error">We couldn't save that. Try again.</Alert>}
        </>
      )}
    </section>
  )
}
