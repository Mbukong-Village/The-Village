interface Props {
  label: string
  checked: boolean
  onChange: (checked: boolean) => void
  hint?: string
}

// An on/off switch: a button with role="switch", so screen readers announce "on" or "off".
export function Switch({ label, checked, onChange, hint }: Props) {
  return (
    <div className="field">
      <button type="button" role="switch" aria-checked={checked} className="switch" onClick={() => onChange(!checked)}>
        <span className="switch-track" aria-hidden="true"><span className="switch-thumb" /></span>
        <span className="switch-label">{label}</span>
      </button>
      {hint && <p className="hint">{hint}</p>}
    </div>
  )
}
