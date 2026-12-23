import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { authApi } from '../api/authApi'
import { useAuth } from '../auth/AuthContext'
import { signUpRoles, type SignUpRole } from '@village/client/api/types'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { PasswordChecklist } from '../components/PasswordChecklist'
import { TextField } from '../components/TextField'
import { fieldErrorsFrom, friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { confirmError, dateOfBirthError, emailError, newPasswordError, today } from '@village/client/lib/validators'

const roleText: Record<SignUpRole, string> = {
  Parent: 'Raising children and looking for support.',
  Mentor: 'A community volunteer, like a doula or coach. Our team confirms Mentors.',
  Specialist: 'A professional who works with young children, like a pediatrician or newborn nurse. Our team checks credentials.',
}

export function RegisterPage() {
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  // Set when the account exists but the user still has to do something: verify their email, or log in
  // because signing in straight after sign-up failed.
  const [done, setDone] = useState<{ email: string; verify: boolean }>()
  const { login } = useAuth()
  const navigate = useNavigate()
  const form = useForm(
    { email: '', password: '', confirm: '', dateOfBirth: '', role: '' },
    (v) => ({
      email: emailError(v.email),
      password: newPasswordError(v.password),
      confirm: confirmError(v.password, v.confirm),
      dateOfBirth: dateOfBirthError(v.dateOfBirth),
      role: v.role ? undefined : 'Choose how you’ll take part in The Village.',
    }),
  )

  const submit = form.handleSubmit(async (v) => {
    setBusy(true)
    setFormError(undefined)
    try {
      const email = v.email.trim()
      const result = await authApi.register({ email, password: v.password, dateOfBirth: v.dateOfBirth, role: v.role as SignUpRole })
      if (result.status === 'pending_verification') {
        setDone({ email, verify: true })
        return
      }
      try {
        await login(email, v.password)
        navigate('/profile-setup', { replace: true })
      } catch {
        setDone({ email, verify: false })
      }
    } catch (err) {
      const fields = fieldErrorsFrom(err, ['email', 'password', 'dateOfBirth', 'role'])
      form.setServerErrors(fields)
      setFormError(Object.keys(fields).length ? 'Please fix the highlighted fields and try again.' : friendlyError(err))
    } finally {
      setBusy(false)
    }
  })

  if (done?.verify) {
    return (
      <div className="stack">
        <h1>Check your email</h1>
        <Alert kind="success">Your account has been created. We’ve sent a verification link to <strong>{done.email}</strong>.</Alert>
        <p>Open the link to verify your email, then log in.</p>
        <Link to="/login">Go to log in</Link>
      </div>
    )
  }
  if (done) {
    return (
      <div className="stack">
        <h1>Your account is ready</h1>
        <Alert kind="success">Your account for <strong>{done.email}</strong> has been created.</Alert>
        <p>We couldn’t sign you in just now. Log in to continue.</p>
        <Link to="/login">Go to log in</Link>
      </div>
    )
  }

  const role = form.field('role')
  return (
    <>
      <h1>Create your account</h1>
      <form onSubmit={submit} noValidate>
        {formError && <Alert kind="error">{formError}</Alert>}
        <TextField label="Email" type="email" autoComplete="email" required {...form.field('email')} />
        <TextField label="Password" type="password" autoComplete="new-password" required {...form.field('password')}>
          <PasswordChecklist password={form.values.password} />
        </TextField>
        <TextField label="Confirm password" type="password" autoComplete="new-password" required {...form.field('confirm')} />
        <TextField label="Date of birth" type="date" autoComplete="bday" max={today()} required {...form.field('dateOfBirth')} />

        <fieldset aria-describedby={role.error ? 'role-error' : undefined}>
          <legend>How will you take part?</legend>
          {signUpRoles.map((r) => (
            <label key={r} className="choice">
              <input type="radio" name="role" value={r} checked={role.value === r}
                aria-invalid={role.error ? true : undefined}
                onChange={() => role.onChange(r)} onBlur={role.onBlur} />
              <span><strong>{r}</strong><span className="hint">{roleText[r]}</span></span>
            </label>
          ))}
          {role.error && <p id="role-error" className="field-error">{role.error}</p>}
        </fieldset>

        <Button busy={busy} busyText="Creating your account…">Create account</Button>
      </form>
      <div className="form-footer">
        <span>Already have an account? <Link to="/login">Log in</Link></span>
      </div>
    </>
  )
}
