import { useState } from 'react'
import { authApi } from '../api/authApi'
import { settingsApi } from '../api/settingsApi'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { Skeleton } from '../components/Skeleton'
import { Switch } from '../components/Switch'
import { TextField } from '../components/TextField'
import { ACCOUNT_TEXT, deleteError, exportError } from '../lib/accountText'
import { useLoad } from '../lib/useLoad'
import { FEED_TEXT } from '../lib/videoFeedText'
import type { UserSettings } from '@village/client/api/types'

// /settings: per-account settings. The take-a-break reminder (SPEC.md "The swipe feed (web)"), kept in
// this browser until the API has GET / PUT /users/me/settings, and "Your data": download or delete.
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
      <YourData />
    </section>
  )
}

// Download a copy of your data (GET /users/me/export) or delete the account (DELETE /users/me).
function YourData() {
  const { accountWasDeleted } = useAuth()
  const [exporting, setExporting] = useState(false)
  const [exportMessage, setExportMessage] = useState<{ ok: boolean, text: string }>()
  const [asking, setAsking] = useState(false)
  const [password, setPassword] = useState('')
  const [deleting, setDeleting] = useState(false)
  const [deleteMessage, setDeleteMessage] = useState<string>()

  async function download() {
    setExporting(true)
    setExportMessage(undefined)
    try {
      saveFile(ACCOUNT_TEXT.exportFile, JSON.stringify(await authApi.exportData(), null, 2))
      setExportMessage({ ok: true, text: ACCOUNT_TEXT.exported })
    } catch (err) {
      setExportMessage({ ok: false, text: exportError(err) })
    } finally {
      setExporting(false)
    }
  }

  async function remove() {
    if (!password) { setDeleteMessage(ACCOUNT_TEXT.passwordMissing); return }
    setDeleting(true)
    setDeleteMessage(undefined)
    try {
      await authApi.deleteAccount(password)
      accountWasDeleted() // the sign-in guard then sends them to / with the goodbye note
    } catch (err) {
      setDeleteMessage(deleteError(err))
      setDeleting(false)
    }
  }

  function close() {
    setAsking(false)
    setPassword('')
    setDeleteMessage(undefined)
  }

  return (
    <>
      <h2>{ACCOUNT_TEXT.heading}</h2>
      <p>{ACCOUNT_TEXT.exportIntro}</p>
      <button type="button" className="btn btn-secondary" onClick={() => void download()} disabled={exporting} aria-busy={exporting || undefined}>
        {exporting ? ACCOUNT_TEXT.exporting : ACCOUNT_TEXT.exportButton}
      </button>
      {exportMessage && <Alert kind={exportMessage.ok ? 'success' : 'error'}>{exportMessage.text}</Alert>}
      <p>{ACCOUNT_TEXT.deleteIntro}</p>
      <button type="button" className="btn btn-danger" onClick={() => setAsking(true)}>{ACCOUNT_TEXT.deleteButton}</button>
      {asking && (
        <ConfirmDialog title={ACCOUNT_TEXT.dialogTitle} confirmLabel={ACCOUNT_TEXT.confirm} busyLabel={ACCOUNT_TEXT.deleting}
          busy={deleting} onConfirm={() => void remove()} onCancel={close}>
          <p>{ACCOUNT_TEXT.removed}</p>
          <p>{ACCOUNT_TEXT.kept}</p>
          <TextField label={ACCOUNT_TEXT.passwordLabel} name="delete-password" type="password" autoComplete="current-password"
            required value={password} onChange={setPassword} error={deleteMessage} />
        </ConfirmDialog>
      )}
    </>
  )
}

// Saves text as a file through a temporary download link.
function saveFile(name: string, text: string) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }))
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.append(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 1000)
}
