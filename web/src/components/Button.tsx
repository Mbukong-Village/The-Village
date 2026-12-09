import type { ReactNode } from 'react'

interface Props {
  children: ReactNode
  busy?: boolean
  busyText?: string
  variant?: 'primary' | 'secondary' | 'danger'
  type?: 'submit' | 'button'
  onClick?: () => void
  /** A fuller name for screen readers, e.g. "Approve Wren's post" for a button showing "Approve". */
  label?: string
}

export function Button({ children, busy, busyText, variant = 'primary', type = 'submit', onClick, label }: Props) {
  return (
    <button type={type} className={`btn btn-${variant}`} disabled={busy} aria-busy={busy || undefined} aria-label={label} onClick={onClick}>
      {busy ? (busyText ?? 'Please wait…') : children}
    </button>
  )
}
