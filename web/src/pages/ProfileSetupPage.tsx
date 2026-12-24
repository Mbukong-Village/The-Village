import { useState } from 'react'
import { useNavigate } from 'react-router'
import { authApi } from '../api/authApi'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { TextField } from '../components/TextField'
import { fieldErrorsFrom, friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { requiredText } from '@village/client/lib/validators'

const PHONE = /^[0-9+\-() ]{7,32}$/

export function ProfileSetupPage() {
  const { user, setUser } = useAuth()
  const navigate = useNavigate()
  const p = user?.profile
  const firstTime = !user?.profileComplete
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  const form = useForm(
    {
      firstName: p?.firstName ?? '',
      lastName: p?.lastName ?? '',
      displayName: p?.displayName ?? '',
      phone: p?.phone ?? '',
      bio: p?.bio ?? '',
    },
    (v) => ({
      firstName: requiredText(v.firstName, 'first name', 100),
      lastName: requiredText(v.lastName, 'last name', 100),
      displayName: requiredText(v.displayName, 'display name', 100),
      phone: v.phone.trim() && !PHONE.test(v.phone.trim()) ? 'Enter a phone number using digits, spaces, +, - or ( ).' : undefined,
      bio: v.bio.length > 500 ? `Keep your bio under 500 characters (now ${v.bio.length}).` : undefined,
    }),
  )

  const submit = form.handleSubmit(async (v) => {
    setBusy(true)
    setFormError(undefined)
    try {
      setUser(await authApi.updateProfile({
        firstName: v.firstName.trim(), lastName: v.lastName.trim(), displayName: v.displayName.trim(),
        phone: v.phone.trim() || undefined, bio: v.bio.trim() || undefined,
      }))
      navigate('/dashboard', { replace: true })
    } catch (err) {
      form.setServerErrors(fieldErrorsFrom(err, ['firstName', 'lastName', 'displayName', 'phone', 'bio']))
      setFormError(friendlyError(err))
      setBusy(false)
    }
  })

  return (
    <>
      <h1>{firstTime ? 'Set up your profile' : 'Edit your profile'}</h1>
      {firstTime && <p className="muted">Tell the community a little about you. You can change this later.</p>}
      <form onSubmit={submit} noValidate>
        {formError && <Alert kind="error">{formError}</Alert>}
        <TextField label="First name" autoComplete="given-name" required {...form.field('firstName')} />
        <TextField label="Last name" autoComplete="family-name" required {...form.field('lastName')} />
        <TextField label="Display name" autoComplete="nickname" required hint="This is the name other members see." {...form.field('displayName')} />
        <TextField label="Phone" type="tel" autoComplete="tel" {...form.field('phone')} />
        <TextField label="About you" multiline hint={`${form.values.bio.length}/500`} {...form.field('bio')} />
        <Button busy={busy} busyText="Saving…">{firstTime ? 'Save and continue' : 'Save changes'}</Button>
      </form>
    </>
  )
}
