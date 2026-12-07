import type { ReactNode } from 'react'

// Errors interrupt screen readers (role="alert"); success messages are announced politely.
export function Alert({ kind, children }: { kind: 'error' | 'success'; children: ReactNode }) {
  return (
    <div className={`alert alert-${kind}`} role={kind === 'error' ? 'alert' : 'status'}>
      {children}
    </div>
  )
}
