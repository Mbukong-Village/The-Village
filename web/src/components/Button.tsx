import type { ReactNode } from 'react'

interface Props {
  children: ReactNode
  busy?: boolean
  busyText?: string
  variant?: 'primary' | 'secondary' | 'danger'
  type?: 'submit' | 'button'
  onClick?: () => void
}

export function Button({ children, busy, busyText, variant = 'primary', type = 'submit', onClick }: Props) {
  return (
    <button type={type} className={`btn btn-${variant}`} disabled={busy} aria-busy={busy || undefined} onClick={onClick}>
      {busy ? (busyText ?? 'Please wait…') : children}
    </button>
  )
}
