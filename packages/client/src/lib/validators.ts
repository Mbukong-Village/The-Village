import { MINIMUM_AGE, ageOn, isEmail, isStrongPassword } from './rules'

export const today = () => new Date().toISOString().slice(0, 10)

export function emailError(email: string): string | undefined {
  if (!email.trim()) return 'Enter your email address.'
  if (!isEmail(email)) return 'Enter an email like name@example.com.'
}

export function newPasswordError(password: string): string | undefined {
  if (!password) return 'Choose a password.'
  if (!isStrongPassword(password)) return 'Your password needs to meet every rule below.'
}

export function confirmError(password: string, confirm: string): string | undefined {
  if (!confirm) return 'Type your password again.'
  if (confirm !== password) return "The passwords don't match."
}

export function dateOfBirthError(dob: string): string | undefined {
  if (!dob) return 'Enter your date of birth.'
  if (dob > today()) return "That date is in the future. Check your date of birth."
  if (ageOn(dob) < MINIMUM_AGE)
    return `Children under ${MINIMUM_AGE} can't have their own account. A parent can add them after signing up.`
}

export function requiredText(value: string, label: string, max: number): string | undefined {
  if (!value.trim()) return `Enter your ${label}.`
  if (value.trim().length > max) return `Keep your ${label} under ${max} characters.`
}
