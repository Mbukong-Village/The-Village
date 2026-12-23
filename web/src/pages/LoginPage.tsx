import { useState } from 'react'
import { Link } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { TextField } from '../components/TextField'
import { friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { emailError } from '@village/client/lib/validators'

export function LoginPage() {
  const { login } = useAuth()
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  const form = useForm({ email: '', password: '' }, (v) => ({
    email: emailError(v.email),
    password: v.password ? undefined : 'Enter your password.',
  }))

  // On success the signed-in redirect takes the user back where they were going.
  const submit = form.handleSubmit(async ({ email, password }) => {
    setBusy(true)
    setFormError(undefined)
    try {
      await login(email, password)
    } catch (err) {
      setFormError(friendlyError(err))
      setBusy(false)
    }
  })

  return (
    <>
      <h1>Log in</h1>
      <form onSubmit={submit} noValidate>
        {formError && <Alert kind="error">{formError}</Alert>}
        <TextField label="Email" type="email" autoComplete="email" required {...form.field('email')} />
        <TextField label="Password" type="password" autoComplete="current-password" required {...form.field('password')} />
        <Button busy={busy} busyText="Logging in…">Log in</Button>
      </form>
      <div className="form-footer">
        <Link to="/forgot-password">Forgot your password?</Link>
        <span>New to The Village? <Link to="/register">Create an account</Link></span>
      </div>
    </>
  )
}
