import { useState } from 'react'
import { Link } from 'react-router'
import { authApi } from '../api/authApi'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { TextField } from '../components/TextField'
import { friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { emailError } from '@village/client/lib/validators'

export function ForgotPasswordPage() {
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  const [sentTo, setSentTo] = useState<string>()
  const form = useForm({ email: '' }, (v) => ({ email: emailError(v.email) }))

  const submit = form.handleSubmit(async ({ email }) => {
    setBusy(true)
    setFormError(undefined)
    try {
      await authApi.forgotPassword(email.trim())
      setSentTo(email.trim())
    } catch (err) {
      setFormError(friendlyError(err))
    } finally {
      setBusy(false)
    }
  })

  return (
    <>
      <h1>Reset your password</h1>
      {sentTo ? (
        <div className="stack">
          {/* Same message whether or not the account exists, like the API. */}
          <Alert kind="success">If there’s an account for <strong>{sentTo}</strong>, we’ve sent it a reset link. Check your email.</Alert>
          <p className="muted">The link works once and expires in 30 minutes.</p>
        </div>
      ) : (
        <form onSubmit={submit} noValidate>
          <p className="muted">Enter the email you signed up with and we’ll send you a link to choose a new password.</p>
          {formError && <Alert kind="error">{formError}</Alert>}
          <TextField label="Email" type="email" autoComplete="email" required {...form.field('email')} />
          <Button busy={busy} busyText="Sending…">Send reset link</Button>
        </form>
      )}
      <div className="form-footer">
        <Link to="/login">Back to log in</Link>
      </div>
    </>
  )
}
