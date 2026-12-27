import { useState, type FormEvent } from 'react'
import { adminUserApi } from '../api/adminUserApi'
import type { UserSummary } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { PEOPLE_TEXT as T, STATUS_LABEL, STATUS_REASON_MAX, peopleError, whoIs } from '../lib/adminUserText'
import { useLoad } from '../lib/useLoad'
import { Alert } from './Alert'
import { Button } from './Button'
import { ConfirmDialog } from './ConfirmDialog'
import { Skeleton } from './Skeleton'
import { TextField } from './TextField'

const PAGE_SIZE = 20
type Status = UserSummary['status']
interface Search { q: string; status: Status | ''; page: number }
type Asking = { kind: 'status'; user: UserSummary; to: 'suspended' | 'active' } | { kind: 'reset'; user: UserSummary }

// Admin page → People: find someone, suspend or lift, send a reset link (GET /users,
// PATCH /users/{id}/status, POST /users/{id}/password-reset).
export function AdminPeople() {
  const { user: me } = useAuth()
  const [draft, setDraft] = useState<{ q: string; status: Status | '' }>({ q: '', status: '' })
  const [search, setSearch] = useState<Search>({ q: '', status: '', page: 1 })
  const [reload, setReload] = useState(0)
  const people = useLoad(`people:${JSON.stringify(search)}:${reload}`, () => adminUserApi.listUsers({
    q: search.q || undefined, status: search.status || undefined, page: search.page, pageSize: PAGE_SIZE,
  }))
  const [asking, setAsking] = useState<Asking>()
  const [done, setDone] = useState<string>()

  function find(e: FormEvent) {
    e.preventDefault()
    setDone(undefined)
    setSearch({ ...draft, q: draft.q.trim(), page: 1 })
  }

  function finished(message: string) {
    setAsking(undefined)
    setDone(message)
    setReload((n) => n + 1)
  }

  const pages = people.data ? Math.max(1, Math.ceil(people.data.total / PAGE_SIZE)) : 1

  return (
    <section className="panel" aria-labelledby="people-heading">
      <h2 id="people-heading">{T.heading}</h2>
      <p className="muted">{T.intro}</p>
      <form className="people-search" onSubmit={find} role="search" noValidate>
        <TextField label={T.searchLabel} name="people-q" type="search" value={draft.q} showOptional={false}
          onChange={(q) => setDraft((d) => ({ ...d, q }))} />
        <div className="field">
          <label htmlFor="people-status">{T.statusLabel}</label>
          <select id="people-status" value={draft.status} onChange={(e) => setDraft((d) => ({ ...d, status: e.target.value as Status | '' }))}>
            <option value="">{T.anyStatus}</option>
            {(Object.keys(STATUS_LABEL) as Status[]).map((s) => <option key={s} value={s}>{STATUS_LABEL[s]}</option>)}
          </select>
        </div>
        <Button variant="secondary">{T.search}</Button>
      </form>

      {done && <Alert kind="success">{done}</Alert>}
      {people.loading ? <Skeleton label={T.loading} lines={3} />
        : people.error !== undefined ? (
          <Alert kind="error">
            {T.loadFailed} {peopleError(people.error)} <button type="button" className="link-button" onClick={people.retry}>Try again</button>
          </Alert>
        ) : people.data!.items.length === 0 ? <p>{T.none}</p> : (
          <>
            <p className="muted" aria-live="polite">{T.count(people.data!.total)}</p>
            <ul className="people-list">
              {people.data!.items.map((u) => {
                const isMe = u.id === me?.id
                const isAdmin = u.roles.includes('Admin')
                return (
                  <li key={u.id} className="person">
                    <div className="person-top">
                      <div>
                        <p className="profile-name">{u.displayName?.trim() || T.noName}{isMe && ` (${T.you})`}</p>
                        <p className="person-email">{u.email}</p>
                      </div>
                      <p className={`badge${u.status === 'suspended' ? ' badge-danger' : ''}`}>{STATUS_LABEL[u.status]}</p>
                    </div>
                    <p className="muted">{u.roles.length ? u.roles.join(', ') : 'No role yet'}</p>
                    <div className="person-actions">
                      {!isMe && !isAdmin && (u.status === 'suspended'
                        ? <Button type="button" variant="secondary" label={`${T.lift}: ${whoIs(u)}`}
                          onClick={() => { setDone(undefined); setAsking({ kind: 'status', user: u, to: 'active' }) }}>{T.lift}</Button>
                        : <Button type="button" variant="danger" label={`${T.suspend} ${whoIs(u)}`}
                          onClick={() => { setDone(undefined); setAsking({ kind: 'status', user: u, to: 'suspended' }) }}>{T.suspend}</Button>)}
                      <Button type="button" variant="secondary" label={`${T.sendReset} to ${whoIs(u)}`}
                        onClick={() => { setDone(undefined); setAsking({ kind: 'reset', user: u }) }}>{T.sendReset}</Button>
                    </div>
                  </li>
                )
              })}
            </ul>
            {pages > 1 && (
              <nav className="pager" aria-label="People pages">
                <button type="button" className="btn btn-secondary" disabled={search.page <= 1}
                  onClick={() => setSearch((s) => ({ ...s, page: s.page - 1 }))}>{T.previous}</button>
                <span>{T.pageOf(search.page, pages)}</span>
                <button type="button" className="btn btn-secondary" disabled={search.page >= pages}
                  onClick={() => setSearch((s) => ({ ...s, page: s.page + 1 }))}>{T.next}</button>
              </nav>
            )}
          </>
        )}

      {asking?.kind === 'status' && (
        <StatusDialog user={asking.user} to={asking.to} onCancel={() => setAsking(undefined)}
          onDone={() => finished(asking.to === 'suspended' ? T.suspended(whoIs(asking.user)) : T.lifted(whoIs(asking.user)))} />
      )}
      {asking?.kind === 'reset' && (
        <ResetDialog user={asking.user} onCancel={() => setAsking(undefined)} onDone={() => finished(T.resetSent(whoIs(asking.user)))} />
      )}
    </section>
  )
}

function StatusDialog({ user, to, onCancel, onDone }: { user: UserSummary; to: 'suspended' | 'active'; onCancel: () => void; onDone: () => void }) {
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  const suspending = to === 'suspended'

  async function confirm() {
    const trimmed = reason.trim()
    if (!trimmed) return setError(T.reasonMissing)
    if (trimmed.length > STATUS_REASON_MAX) return setError(T.reasonTooLong)
    setBusy(true)
    setError(undefined)
    try {
      await adminUserApi.setUserStatus(user.id, to, trimmed)
      onDone()
    } catch (err) {
      setError(peopleError(err))
      setBusy(false)
    }
  }

  return (
    <ConfirmDialog title={suspending ? T.suspendTitle(whoIs(user)) : T.liftTitle(whoIs(user))}
      confirmLabel={suspending ? T.suspend : T.lift} busyLabel={suspending ? T.suspending : T.lifting} busy={busy}
      confirmVariant={suspending ? 'danger' : 'primary'} onConfirm={() => void confirm()} onCancel={onCancel}>
      <p>{suspending ? T.suspendBody : T.liftBody}</p>
      <TextField label={T.reasonLabel} name="status-reason" multiline required value={reason} onChange={setReason}
        hint={T.reasonHint} error={error} />
    </ConfirmDialog>
  )
}

function ResetDialog({ user, onCancel, onDone }: { user: UserSummary; onCancel: () => void; onDone: () => void }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()

  async function confirm() {
    setBusy(true)
    setError(undefined)
    try {
      await adminUserApi.sendPasswordReset(user.id)
      onDone()
    } catch (err) {
      setError(peopleError(err))
      setBusy(false)
    }
  }

  return (
    <ConfirmDialog title={T.resetTitle(whoIs(user))} confirmLabel={T.sendReset} busyLabel={T.sending} busy={busy}
      confirmVariant="primary" onConfirm={() => void confirm()} onCancel={onCancel}>
      <p>{T.resetBody}</p>
      {error && <Alert kind="error">{error}</Alert>}
    </ConfirmDialog>
  )
}
