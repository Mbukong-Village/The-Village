import type { ReactNode } from 'react'

interface Props {
  label: string
  name: string
  value: string
  onChange: (value: string) => void
  onBlur?: () => void
  error?: string
  hint?: ReactNode
  type?: string
  autoComplete?: string
  required?: boolean
  multiline?: boolean
  max?: string
  /** Mark fields that aren't required as "(optional)". Off for things like a search box. */
  showOptional?: boolean
  children?: ReactNode
}

// Label, input, hint and error, wired together for screen readers.
export function TextField({ label, name, value, onChange, onBlur, error, hint, type = 'text',
  autoComplete, required, multiline, max, showOptional = true, children }: Props) {
  const id = `field-${name}`
  const hintId = hint ? `${id}-hint` : undefined
  const errorId = error ? `${id}-error` : undefined
  const describedBy = [hintId, errorId].filter(Boolean).join(' ') || undefined
  const common = {
    id, name, value,
    'aria-invalid': error ? true : undefined,
    'aria-describedby': describedBy,
    required,
    onBlur,
  }

  return (
    <div className="field">
      <label htmlFor={id}>
        {label} {!required && showOptional && <span className="optional">(optional)</span>}
      </label>
      {multiline
        ? <textarea {...common} onChange={(e) => onChange(e.target.value)} />
        : <input {...common} type={type} autoComplete={autoComplete} max={max} onChange={(e) => onChange(e.target.value)} />}
      {hint && <div id={hintId} className="hint">{hint}</div>}
      {children}
      {error && <p id={errorId} className="field-error">{error}</p>}
    </div>
  )
}
