import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { familyApi } from '../api/familyApi'
import { ApiError, type Child } from '@village/client/api/types'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { SelectField } from '../components/SelectField'
import { Skeleton } from '../components/Skeleton'
import { Switch } from '../components/Switch'
import { TextField } from '../components/TextField'
import { MONTH_NAMES, NICKNAME_MAX, birthDateError, nicknameError, yearOptions } from '@village/client/lib/childRules'
import { fieldErrorsFrom, friendlyError } from '@village/client/lib/errors'
import { useForm } from '../lib/useForm'
import { useLoad } from '../lib/useLoad'

// /children/new adds a child; /children/:id edits one (and can remove it).
export function ChildProfilePage() {
  const { id } = useParams()
  const { data: child, error: loadError, retry } = useLoad(id ?? '', () =>
    id ? familyApi.getChild(id) : Promise.resolve(undefined))

  if (!id) return <ChildForm key="new" />
  if (loadError instanceof ApiError && loadError.status === 404)
    return (
      <div className="stack">
        <h1>Profile not found</h1>
        <p>{friendlyError(loadError)}</p>
        <Link to="/dashboard">Back to your family</Link>
      </div>
    )
  if (loadError)
    return (
      <div className="stack">
        <h1>Edit child</h1>
        <Alert kind="error">{friendlyError(loadError)}</Alert>
        <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
        <Link to="/dashboard">Back to your family</Link>
      </div>
    )
  if (!child) return <Skeleton label="Loading the profile…" lines={6} />
  return <ChildForm key={child.id} child={child} />
}

function ChildForm({ child }: { child?: Child }) {
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)
  const [formError, setFormError] = useState<string>()
  const [confirming, setConfirming] = useState(false)
  const [removing, setRemoving] = useState(false)
  const [removeError, setRemoveError] = useState<string>()

  const form = useForm(
    {
      nickname: child?.nickname ?? '',
      birthMonth: child ? String(child.birthMonth) : '',
      birthYear: child ? String(child.birthYear) : '',
      expecting: child?.isExpecting ? 'yes' : '',
    },
    (v) => ({
      nickname: nicknameError(v.nickname),
      // One message for the month-and-year pair, shown under both pickers.
      birthMonth: birthDateError(Number(v.birthYear) || undefined, Number(v.birthMonth) || undefined, v.expecting === 'yes'),
    }),
  )
  const expecting = form.values.expecting === 'yes'
  const years = yearOptions(expecting)
  const month = form.field('birthMonth')
  const year = form.field('birthYear')
  const dateError = month.error ?? year.error
  const word = expecting ? 'Due' : 'Birth'

  function setExpecting(on: boolean) {
    form.field('expecting').onChange(on ? 'yes' : '')
    // Keep the year only if the picker still offers it.
    if (form.values.birthYear && !yearOptions(on).includes(Number(form.values.birthYear))) year.onChange('')
  }

  const submit = form.handleSubmit(async (v) => {
    setBusy(true)
    setFormError(undefined)
    const req = { nickname: v.nickname.trim(), birthYear: Number(v.birthYear), birthMonth: Number(v.birthMonth) }
    try {
      const saved = child ? await familyApi.updateChild(child.id, req) : await familyApi.addChild(req)
      navigate('/dashboard', { state: { notice: child ? `Saved ${saved.nickname}'s profile.` : `Added ${saved.nickname} to your family.` } })
    } catch (err) {
      const fields = fieldErrorsFrom(err, ['nickname', 'birthMonth', 'birthYear'])
      form.setServerErrors({ nickname: fields.nickname, birthMonth: fields.birthMonth ?? fields.birthYear })
      setFormError(friendlyError(err))
      setBusy(false)
    }
  })

  async function remove() {
    if (!child) return
    setRemoving(true)
    setRemoveError(undefined)
    try {
      await familyApi.removeChild(child.id)
      navigate('/dashboard', { state: { notice: `Removed ${child.nickname}'s profile.` } })
    } catch (err) {
      setRemoveError(friendlyError(err))
      setRemoving(false)
    }
  }

  return (
    <>
      <h1>{child ? `Edit ${child.nickname}` : 'Add a child'}</h1>
      <form onSubmit={submit} noValidate>
        {formError && <Alert kind="error">{formError}</Alert>}
        <TextField label="Nickname" required autoComplete="off"
          hint={`What you call them at home. ${form.values.nickname.trim().length}/${NICKNAME_MAX}`}
          {...form.field('nickname')} />

        <Switch label="Expecting a baby" checked={expecting} onChange={setExpecting}
          hint={expecting ? 'Enter the month and year the baby is due.' : 'Switch on if your baby is not born yet.'} />

        <fieldset className="field-pair" aria-describedby={dateError ? 'birth-error' : undefined}>
          <legend>{expecting ? 'When is the baby due?' : 'When was your child born?'}</legend>
          <div className="pair">
            <SelectField label={`${word} month`} placeholder="Month" {...month} invalid={!!dateError}
              describedBy={dateError ? 'birth-error' : undefined}
              options={MONTH_NAMES.map((name, i) => ({ value: String(i + 1), label: name }))} />
            <SelectField label={`${word} year`} placeholder="Year" {...year} invalid={!!dateError}
              describedBy={dateError ? 'birth-error' : undefined}
              options={years.map((y) => ({ value: String(y), label: String(y) }))} />
          </div>
          {dateError && <p id="birth-error" className="field-error">{dateError}</p>}
        </fieldset>

        <Button busy={busy} busyText="Saving…">{child ? 'Save changes' : 'Add child'}</Button>
        <Link to="/dashboard" className="btn btn-secondary">Cancel</Link>
      </form>

      {child && (
        <div className="danger-zone">
          <Button type="button" variant="danger" onClick={() => setConfirming(true)}>Remove {child.nickname}</Button>
        </div>
      )}

      <aside className="privacy-note" aria-label="Privacy">
        <h2>Your child's privacy</h2>
        <p>
          We store only a nickname and the month and year of birth (or the due date), never a full name or exact
          date of birth. We use them to work out your child's age range, show the right stage of the journey, and
          place you in groups with parents of children the same age. Only you can see this profile; other parents
          never see your child's details.
        </p>
      </aside>

      {confirming && child && (
        <ConfirmDialog title={`Remove ${child.nickname}?`} confirmLabel="Remove permanently" busy={removing}
          onConfirm={remove} onCancel={() => { setConfirming(false); setRemoveError(undefined) }}>
          <p>
            This deletes {child.nickname}'s profile permanently. It can't be undone, and you'll leave any groups you
            were in only because of this child.
          </p>
          {removeError && <Alert kind="error">{removeError}</Alert>}
        </ConfirmDialog>
      )}
    </>
  )
}
