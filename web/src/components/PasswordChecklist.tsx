import { passwordRules } from '@village/client/lib/rules'

export function PasswordChecklist({ password, id }: { password: string; id?: string }) {
  return (
    <ul className="checklist" id={id} aria-label="Password rules">
      {passwordRules.map((r) => {
        const met = r.test(password)
        return (
          <li key={r.id} className={met ? 'met' : undefined}>
            {r.label}<span className="visually-hidden">{met ? ' (done)' : ''}</span>
          </li>
        )
      })}
    </ul>
  )
}
