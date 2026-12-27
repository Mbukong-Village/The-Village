import { ApiError, type UserSummary } from '@village/client/api/types'

// What the Admin page's People section says (SPEC.md Sprint 1, "API endpoints": /users).
export const STATUS_REASON_MAX = 500

export const PEOPLE_TEXT = {
  heading: 'People',
  intro: 'Find someone by part of their email or display name. Suspended people can still sign in and read, but can\'t post, comment, upload or host.',
  search: 'Search',
  searchLabel: 'Email or name',
  statusLabel: 'Status',
  anyStatus: 'Any status',
  loading: 'Loading people…',
  loadFailed: "We couldn't load people.",
  none: 'Nobody matches that search.',
  count: (total: number) => (total === 1 ? '1 person' : `${total} people`),
  noName: '(no display name yet)',
  previous: 'Previous',
  next: 'Next',
  pageOf: (page: number, pages: number) => `Page ${page} of ${pages}`,
  suspend: 'Suspend',
  lift: 'Lift suspension',
  sendReset: 'Send reset link',
  suspendTitle: (who: string) => `Suspend ${who}?`,
  liftTitle: (who: string) => `Lift ${who}'s suspension?`,
  suspendBody: "They stay signed in and can read, but can't post, comment, upload or host until you lift it.",
  liftBody: 'They can post, comment, upload and host again at once.',
  reasonLabel: 'Reason',
  reasonHint: `Only staff see this, in the audit log. Up to ${STATUS_REASON_MAX} characters.`,
  reasonMissing: 'Give a reason first.',
  reasonTooLong: `Keep the reason to ${STATUS_REASON_MAX} characters.`,
  suspending: 'Suspending…',
  lifting: 'Lifting…',
  suspended: (who: string) => `${who} is suspended.`,
  lifted: (who: string) => `${who} can post again.`,
  resetTitle: (who: string) => `Send ${who} a reset link?`,
  resetBody: 'We email them a link to choose a new password. Nothing changes until they use it, and you never see the link.',
  sending: 'Sending…',
  resetSent: (who: string) => `A reset link is on its way to ${who}.`,
  you: 'You',
}

export const STATUS_LABEL: Record<UserSummary['status'], string> = {
  active: 'Active',
  pending: 'Waiting for email check',
  suspended: 'Suspended',
}

/** How the person is named in messages: their display name, else their email. */
export const whoIs = (u: UserSummary) => u.displayName?.trim() || u.email

export function peopleError(err: unknown): string {
  if (err instanceof ApiError) {
    switch (err.title) {
      case 'CannotChangeOwnStatus': return "You can't change your own status."
      case 'CannotSuspendAdmin': return "Admins can't be suspended."
      case 'EmailNotVerified': return "They haven't verified their email, so a reset link can't be sent to it."
      case 'TooManyResets': return 'A reset link was sent to them several times in the last hour. Try again later.'
    }
    if (err.status === 404) return "We couldn't find that person. Their account may have been deleted."
    if (err.status === 403) return 'Only Admins can do that.'
    if (err.status === 400 && err.fieldErrors.q) return 'Search for at most 200 characters.'
  }
  return 'Something went wrong. Try again.'
}
