// Rules shared by form validation and the stub; they match the API (SPEC.md decisions 3 and 6).

export const MINIMUM_AGE = 10

export const passwordRules: { id: string; label: string; test: (p: string) => boolean }[] = [
  { id: 'length', label: 'At least 8 characters', test: (p) => p.length >= 8 },
  { id: 'upper', label: 'An uppercase letter', test: (p) => /[A-Z]/.test(p) },
  { id: 'lower', label: 'A lowercase letter', test: (p) => /[a-z]/.test(p) },
  { id: 'digit', label: 'A number', test: (p) => /[0-9]/.test(p) },
  { id: 'symbol', label: 'A symbol, like ! or #', test: (p) => /[^A-Za-z0-9]/.test(p) },
]

export const isStrongPassword = (p: string) => passwordRules.every((r) => r.test(p))

export const isEmail = (e: string) => /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(e.trim())

/** Age in whole years on `today` for a yyyy-mm-dd date of birth. */
export function ageOn(dateOfBirth: string, today = new Date()): number {
  const [y, m, d] = dateOfBirth.split('-').map(Number)
  let age = today.getFullYear() - y
  const beforeBirthday = today.getMonth() + 1 < m || (today.getMonth() + 1 === m && today.getDate() < d)
  if (beforeBirthday) age -= 1
  return age
}
