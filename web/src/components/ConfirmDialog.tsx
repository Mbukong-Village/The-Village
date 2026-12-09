import { useEffect, useRef, type ReactNode } from 'react'

interface Props {
  title: string
  children: ReactNode
  confirmLabel: string
  /** Shown on the confirm button while busy. */
  busyLabel?: string
  busy?: boolean
  /** Keeps the confirm button disabled, e.g. until a choice is made. */
  confirmDisabled?: boolean
  /** 'danger' (default) for removing things, 'primary' for agreeing or going ahead. */
  confirmVariant?: 'danger' | 'primary'
  cancelLabel?: string
  onConfirm: () => void
  onCancel: () => void
}

/*
 * A modal confirmation. Focus starts on Cancel (the safe choice), Tab stays inside the dialog,
 * Escape cancels, and focus goes back to whatever opened it when it closes.
 */
export function ConfirmDialog({ title, children, confirmLabel, busyLabel = 'Removing…', busy, confirmDisabled, confirmVariant = 'danger',
  cancelLabel = 'Cancel', onConfirm, onCancel }: Props) {
  const dialog = useRef<HTMLDivElement>(null)
  const cancel = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null
    cancel.current?.focus()
    return () => opener?.focus()
  }, [])

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'Escape' && !busy) {
      e.preventDefault()
      onCancel()
    }
    if (e.key === 'Tab') {
      const controls = [...(dialog.current?.querySelectorAll<HTMLElement>(
        'button:not(:disabled), input:not(:disabled), textarea:not(:disabled)') ?? [])].filter(tabStop)
      const first = controls[0]
      const last = controls.at(-1)
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last?.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first?.focus() }
    }
  }

  return (
    <div className="overlay" onKeyDown={onKeyDown}>
      <div ref={dialog} className="dialog" role="alertdialog" aria-modal="true" aria-labelledby="dialog-title"
        aria-describedby="dialog-body">
        <h2 id="dialog-title">{title}</h2>
        <div id="dialog-body">{children}</div>
        <div className="dialog-actions">
          <button ref={cancel} type="button" className="btn btn-secondary" onClick={onCancel} disabled={busy}>{cancelLabel}</button>
          <button type="button" className={`btn btn-${confirmVariant}`} onClick={onConfirm} disabled={busy || confirmDisabled} aria-busy={busy || undefined}>
            {busy ? busyLabel : confirmLabel}
          </button>
        </div>
      </div>
    </div>
  )
}

// A radio group is one Tab stop: its checked button, or its first one when none is checked.
function tabStop(el: HTMLElement) {
  if (!(el instanceof HTMLInputElement) || el.type !== 'radio') return true
  const group = [...(el.form ?? el.ownerDocument).querySelectorAll<HTMLInputElement>(`input[type=radio][name="${el.name}"]`)]
  return el.checked || (!group.some((r) => r.checked) && group[0] === el)
}
