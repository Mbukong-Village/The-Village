import { ApiError } from '../api/types'

// Turns API failures into plain-language messages for the top of a form.
export function friendlyError(err: unknown): string {
  if (err instanceof ApiError) {
    switch (err.title) {
      case 'invalid_credentials': return "That email and password don't match. Check them and try again."
      case 'locked_out': return 'Too many failed attempts, so your account is locked for 15 minutes. Try again later, or reset your password.'
      case 'email_not_verified': return 'Please verify your email first. Check your inbox for the link we sent when you signed up.'
      case 'invalid_link': return 'This reset link is invalid or has expired. Request a new one below.'
      case 'child_limit_reached': return 'You can add up to 10 children to your family.'
      case 'child_not_found': return "We couldn't find that child's profile. It may have been removed."
      case 'community_not_found': return 'This community is no longer available.'
      case 'age_mismatch': return 'This community is for parents of children of a different age.'
    }
    if (err.status === 403) return 'Family profiles are for Parent accounts.'
    if (err.status === 429) return 'Too many attempts. Please wait a minute and try again.'
    if (err.status === 400) return 'Please fix the highlighted fields and try again.'
    if (err.status === 401) return 'Your session has ended. Please log in again.'
  }
  if (err instanceof TypeError) return "We couldn't reach The Village. Check your connection and try again."
  return 'Something went wrong on our side. Please try again in a moment.'
}

// Maps the API's validation keys (field names or Identity codes like DuplicateEmail) onto form fields.
export function fieldErrorsFrom(err: unknown, fields: string[]): Record<string, string> {
  if (!(err instanceof ApiError)) return {}
  const out: Record<string, string> = {}
  for (const [key, messages] of Object.entries(err.fieldErrors)) {
    const field =
      /^(Duplicate(Email|UserName)|InvalidEmail)$/.test(key) ? 'email'
      : key.startsWith('Password') ? 'password'
      : key
    if (!fields.includes(field) || out[field]) continue
    out[field] = key.startsWith('Duplicate')
      ? 'An account with this email already exists. Try logging in instead.'
      : messages[0]
  }
  return out
}
