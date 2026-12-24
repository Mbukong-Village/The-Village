interface Props {
  label: string
  name: string
  value: string
  options: { value: string; label: string }[]
  placeholder: string
  onChange: (value: string) => void
  onBlur?: () => void
  invalid?: boolean
  describedBy?: string
}

// A labelled <select>. Its error is shown by the surrounding group (see ChildProfilePage).
export function SelectField({ label, name, value, options, placeholder, onChange, onBlur, invalid, describedBy }: Props) {
  const id = `field-${name}`
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <select id={id} name={name} value={value} onChange={(e) => onChange(e.target.value)} onBlur={onBlur}
        aria-invalid={invalid || undefined} aria-describedby={describedBy}>
        <option value="">{placeholder}</option>
        {options.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
      </select>
    </div>
  )
}
