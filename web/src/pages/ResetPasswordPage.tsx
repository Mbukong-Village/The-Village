import { useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { authApi } from '../api/authApi'
import { ApiError } from '@village/client/api/types'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { PasswordChecklist } from '../components/PasswordChecklist'
import { TextField } from '../components/TextField'
import { fieldErrorsFrom, friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { confirmError, newPasswordError } from '@village/client/lib/validators'

// Opened from the emailed link: /reset-password?email=…&token=…
export function ResetPasswordPage() {
  const [params] = useSearchParams()
  const email = params.get('email') ?? ''
  const token = params.get('token') ?? ''
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  const [linkBroken, setLinkBroken] = useState(!email || !token)
  const [done, setDone] = useState(false)
  const form = useForm({ password: '', confirm: '' }, (v) => ({
    password: newPasswordError(v.password),
    confirm: confirmError(v.password, v.confirm),
  }))

  const submit = form.handleSubmit(async ({ password }) => {
    setBusy(true)
    setFormError(undefined)
    try {
      await authApi.resetPassword(email, token, password)
      setDone(true)
    } catch (err) {
      if (err instanceof ApiError && err.title === 'invalid_link') setLinkBroken(true)
      else {
        form.setServerErrors(fieldErrorsFrom(err, ['password']))
        setFormError(friendlyError(err))
      }
    } finally {
      setBusy(false)
    }
  })

  if (linkBroken) {
    return (
      <div className="stack">
        <h1>This link doesn’t work</h1>
        <Alert kind="error">This reset link is invalid, incomplete or has expired. Links work once and last 30 minutes.</Alert>
        <Link to="/forgot-password">Request a new reset link</Link>
      </div>
    )
  }

  if (done) {
    return (
      <div className="stack">
        <h1>Password changed</h1>
        <Alert kind="success">Your new password is set. For your safety, you’ve been signed out everywhere else.</Alert>
        <Link to="/login">Log in with your new password</Link>
      </div>
    )
  }

  return (
    <>
      <h1>Choose a new password</h1>
      <form onSubmit={submit} noValidate>
        <p className="muted">For <strong>{email}</strong></p>
        {formError && <Alert kind="error">{formError}</Alert>}
        <TextField label="New password" type="password" autoComplete="new-password" required {...form.field('password')}>
          <PasswordChecklist password={form.values.password} />
        </TextField>
        <TextField label="Confirm new password" type="password" autoComplete="new-password" required {...form.field('confirm')} />
        <Button busy={busy} busyText="Saving…">Save new password</Button>
      </form>
    </>
  )
}
