import { useState, type FormEvent } from 'react'

export type Errors<T> = Partial<Record<keyof T, string>>

/*
 * Small form helper: a field's error shows after the user leaves it or after the first submit.
 * On a failed submit, focus moves to the first invalid field. Server errors can be set per field
 * and clear as soon as that field is edited.
 */
export function useForm<T extends Record<string, string>>(initial: T, validate: (values: T) => Errors<T>) {
  const [values, setValues] = useState<T>(initial)
  const [touched, setTouched] = useState<Partial<Record<keyof T, boolean>>>({})
  const [submitted, setSubmitted] = useState(false)
  const [serverErrors, setServerErrors] = useState<Errors<T>>({})

  const clientErrors = validate(values)

  const errorFor = (name: keyof T) =>
    serverErrors[name] ?? (touched[name] || submitted ? clientErrors[name] : undefined)

  const field = (name: keyof T) => ({
    name: name as string,
    value: values[name],
    error: errorFor(name),
    onChange: (value: string) => {
      setValues((v) => ({ ...v, [name]: value }))
      setServerErrors((e) => ({ ...e, [name]: undefined }))
    },
    onBlur: () => setTouched((t) => ({ ...t, [name]: true })),
  })

  const handleSubmit = (onValid: (values: T) => void | Promise<void>) => (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault()
    setSubmitted(true)
    // Validators return { field: undefined } for valid fields, so only count real messages.
    const first = Object.entries(validate(values)).find(([, message]) => message)?.[0]
    if (first) {
      focusField(e.currentTarget, first)
      return
    }
    return onValid(values)
  }

  return { values, field, errorFor, handleSubmit, setServerErrors }
}

export function focusField(form: HTMLFormElement, name: string) {
  const el = form.elements.namedItem(name)
  if (el instanceof RadioNodeList) (el[0] as HTMLElement | undefined)?.focus()
  else (el as HTMLElement | null)?.focus()
}
