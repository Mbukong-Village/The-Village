import { useState, type FormEvent } from 'react'
import { adminUserApi } from '../api/adminUserApi'
import { ASSIGNABLE_ROLES, type AssignableRole, type UserSummary } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { FIXED_ROLES, PEOPLE_TEXT as T, ROLE_HINT, STATUS_LABEL, STATUS_REASON_MAX, peopleError, whoIs } from '../lib/adminUserText'
import { useLoad } from '../lib/useLoad'
import { Alert } from './Alert'
import { Button } from './Button'
import { ConfirmDialog } from './ConfirmDialog'
import { Skeleton } from './Skeleton'
import { TextField } from './TextField'

const PAGE_SIZE = 20
type Status = UserSummary['status']
interface Draft { q: string; status: Status | ''; waiting: boolean }
interface Search extends Draft { page: number }
type Asking =
  | { kind: 'status'; user: UserSummary; to: 'suspended' | 'active' }
  | { kind: 'reset'; user: UserSummary }
  | { kind: 'approve' | 'reject'; user: UserSummary; role: string }
  | { kind: 'roles'; user: UserSummary }

const assignable = (roles: string[]) => roles.filter((r): r is AssignableRole => (ASSIGNABLE_ROLES as readonly string[]).includes(r))

// Admin page → People: find someone, suspend or lift, send a reset link, change roles and decide role
// requests (GET /users, PATCH /users/{id}/status, POST /users/{id}/password-reset, PUT /users/{id}/roles,
// POST /users/{id}/role-requests/{role}/reject).
export function AdminPeople() {
  const { user: me } = useAuth()
  const [draft, setDraft] = useState<Draft>({ q: '', status: '', waiting: false })
  const [search, setSearch] = useState<Search>({ q: '', status: '', waiting: false, page: 1 })
  const [reload, setReload] = useState(0)
  const people = useLoad(`people:${JSON.stringify(search)}:${reload}`, () => adminUserApi.listUsers({
    q: search.q || undefined, status: search.status || undefined, requests: search.waiting ? 'pending' : undefined,
    page: search.page, pageSize: PAGE_SIZE,
  }))
  const [asking, setAsking] = useState<Asking>()
  const [done, setDone] = useState<string>()

  function find(e: FormEvent) {
    e.preventDefault()
    setDone(undefined)
    setSearch({ ...draft, q: draft.q.trim(), page: 1 })
  }

  function ask(next: Asking) {
    setDone(undefined)
    setAsking(next)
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
        <label className="checkbox people-waiting">
          <input type="checkbox" checked={draft.waiting} onChange={(e) => setDraft((d) => ({ ...d, waiting: e.target.checked }))} />
          {T.waitingOnly}
        </label>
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
                    <p className="muted">{u.roles.length ? u.roles.join(', ') : T.noRole}</p>
                    {u.pendingRoles.length > 0 && (
                      <div className="person-request">
                        <p>{T.waiting(u.pendingRoles)}</p>
                        <div className="person-actions">
                          {u.pendingRoles.map((role) => (
                            <span key={role} className="person-actions">
                              <Button type="button" label={`${T.approve(role)}: ${whoIs(u)}`}
                                onClick={() => ask({ kind: 'approve', user: u, role })}>{T.approve(role)}</Button>
                              <Button type="button" variant="secondary" label={`${T.reject(role)}: ${whoIs(u)}`}
                                onClick={() => ask({ kind: 'reject', user: u, role })}>{T.reject(role)}</Button>
                            </span>
                          ))}
                        </div>
                      </div>
                    )}
                    <div className="person-actions">
                      {!isMe && !isAdmin && (u.status === 'suspended'
                        ? <Button type="button" variant="secondary" label={`${T.lift}: ${whoIs(u)}`}
                          onClick={() => ask({ kind: 'status', user: u, to: 'active' })}>{T.lift}</Button>
                        : <Button type="button" variant="danger" label={`${T.suspend} ${whoIs(u)}`}
                          onClick={() => ask({ kind: 'status', user: u, to: 'suspended' })}>{T.suspend}</Button>)}
                      <Button type="button" variant="secondary" label={`${T.changeRoles}: ${whoIs(u)}`}
                        onClick={() => ask({ kind: 'roles', user: u })}>{T.changeRoles}</Button>
                      <Button type="button" variant="secondary" label={`${T.sendReset} to ${whoIs(u)}`}
                        onClick={() => ask({ kind: 'reset', user: u })}>{T.sendReset}</Button>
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
      {asking?.kind === 'approve' && (
        <ApproveDialog user={asking.user} role={asking.role} onCancel={() => setAsking(undefined)}
          onDone={() => finished(T.approved(whoIs(asking.user), asking.role))} />
      )}
      {asking?.kind === 'reject' && (
        <RejectDialog user={asking.user} role={asking.role} onCancel={() => setAsking(undefined)}
          onDone={() => finished(T.rejected(whoIs(asking.user), asking.role))} />
      )}
      {asking?.kind === 'roles' && (
        <RolesDialog user={asking.user} onCancel={() => setAsking(undefined)} onDone={() => finished(T.rolesSaved(whoIs(asking.user)))} />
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

// Runs one call for a dialog: busy while it runs, the friendly error if it fails.
function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()
  async function run(call: () => Promise<unknown>, onDone: () => void) {
    setBusy(true)
    setError(undefined)
    try {
      await call()
      onDone()
    } catch (err) {
      setError(peopleError(err))
      setBusy(false)
    }
  }
  return { busy, error, setError, run }
}

function ApproveDialog({ user, role, onCancel, onDone }: { user: UserSummary; role: string; onCancel: () => void; onDone: () => void }) {
  const { busy, error, run } = useAction()
  // Approving is granting the role: the roles they have, plus this one.
  const roles = assignable([...user.roles, role])
  return (
    <ConfirmDialog title={T.approveTitle(whoIs(user), role)} confirmLabel={T.approve(role)} busyLabel={T.approving} busy={busy}
      confirmVariant="primary" onConfirm={() => void run(() => adminUserApi.setUserRoles(user.id, roles), onDone)} onCancel={onCancel}>
      <p>{T.approveBody(role)}</p>
      {error && <Alert kind="error">{error}</Alert>}
    </ConfirmDialog>
  )
}

function RejectDialog({ user, role, onCancel, onDone }: { user: UserSummary; role: string; onCancel: () => void; onDone: () => void }) {
  const [reason, setReason] = useState('')
  const { busy, error, setError, run } = useAction()

  function confirm() {
    const trimmed = reason.trim()
    if (!trimmed) return setError(T.reasonMissing)
    if (trimmed.length > STATUS_REASON_MAX) return setError(T.reasonTooLong)
    void run(() => adminUserApi.rejectRoleRequest(user.id, role, trimmed), onDone)
  }

  return (
    <ConfirmDialog title={T.rejectTitle(whoIs(user), role)} confirmLabel={T.reject(role)} busyLabel={T.rejecting} busy={busy}
      confirmVariant="danger" onConfirm={confirm} onCancel={onCancel}>
      <p>{T.rejectBody}</p>
      <TextField label={T.reasonLabel} name="reject-reason" multiline required value={reason} onChange={setReason}
        hint={T.reasonHint} error={error} />
    </ConfirmDialog>
  )
}

function RolesDialog({ user, onCancel, onDone }: { user: UserSummary; onCancel: () => void; onDone: () => void }) {
  const [roles, setRoles] = useState<AssignableRole[]>(assignable(user.roles))
  const { busy, error, run } = useAction()
  const fixed = user.roles.filter((r) => FIXED_ROLES.includes(r))
  const toggle = (role: AssignableRole, on: boolean) =>
    setRoles((rs) => (on ? [...rs, role] : rs.filter((r) => r !== role)))

  return (
    <ConfirmDialog title={T.rolesTitle(whoIs(user))} confirmLabel={T.saveRoles} busyLabel={T.saving} busy={busy}
      confirmVariant="primary" onConfirm={() => void run(() => adminUserApi.setUserRoles(user.id, roles), onDone)} onCancel={onCancel}>
      <fieldset className="role-choices">
        <legend>{T.rolesLegend}</legend>
        {ASSIGNABLE_ROLES.map((role) => (
          <label key={role} className="check">
            <input type="checkbox" checked={roles.includes(role)} disabled={busy} onChange={(e) => toggle(role, e.target.checked)} />
            <span>{role}<span className="muted role-hint">{ROLE_HINT[role]}</span></span>
          </label>
        ))}
      </fieldset>
      {fixed.length > 0 && <p className="muted">{T.rolesFixed(fixed)}</p>}
      {error && <Alert kind="error">{error}</Alert>}
    </ConfirmDialog>
  )
}
