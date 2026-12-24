import { ApiError, type PersonalDetail, type Post, type ReportReason } from '../api/types'
import { friendlyError } from './errors'

// Wording for posts: how long ago, counts, report reasons and error messages.

const MINUTE = 60_000
const HOUR = 60 * MINUTE
const DAY = 24 * HOUR
const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`
const dateFormat = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })

/** "just now", "5 minutes ago", "3 hours ago", "2 days ago", then the date ("3 Dec 2026") after a week. */
export function timeAgo(iso: string, now = Date.now()): string {
  const then = Date.parse(iso)
  const ago = now - then
  if (ago < MINUTE) return 'just now' // also a clock that runs a little behind the server's
  if (ago < HOUR) return `${plural(Math.floor(ago / MINUTE), 'minute')} ago`
  if (ago < DAY) return `${plural(Math.floor(ago / HOUR), 'hour')} ago`
  if (ago < 7 * DAY) return `${plural(Math.floor(ago / DAY), 'day')} ago`
  return dateFormat.format(then)
}

export const likeCountText = (n: number) => plural(n, 'like')
export const commentCountText = (n: number) => plural(n, 'comment')

export const REPORT_REASONS: { value: ReportReason; label: string }[] = [
  { value: 'harmful', label: 'Harmful or unsafe' },
  { value: 'child_safety', label: 'Puts a child at risk' },
  { value: 'harassment', label: 'Bullying or harassment' },
  { value: 'spam', label: 'Spam or advertising' },
  { value: 'personal_info', label: "Shares someone's personal details" },
  { value: 'other', label: 'Something else' },
]
export const REPORT_NOTE_MAX = 500

/** Plain-language message for a failed post action (codes from api/postApi.ts). */
export function postError(err: unknown): string {
  if (err instanceof ApiError) {
    switch (err.title) {
      case 'PostNotFound': return "This post isn't available any more."
      case 'CommunityNotFound': return 'This community is no longer available.'
      case 'CommentNotFound': return "This comment isn't available any more."
      case 'PostLocked': return "This post is locked, so it can't take new comments."
      case 'PostAwaitingReview': return "This post is waiting for a moderator to check it, so it can't take comments or likes yet."
      case 'CommentAwaitingReview': return "This comment is waiting for a moderator to check it, so it can't be liked yet."
      case 'NotAMember': return 'Only members of this community can do that. Join it first.'
      case 'NotAuthor': return 'Only the person who wrote this can change it.'
      case 'CannotBlockSelf': return "You can't block yourself."
      case 'RateLimited': return rateLimitText(err.extras.retryAfterSeconds)
      case 'AccountSuspended': return "Your account is suspended, so you can't post right now."
      case 'EmailUnverified': return 'Verify your email address to post.'
      case 'CommunityArchived': return 'This community is archived, so it can be read but not added to.'
      case 'ContentBlocked': return "This can't be posted because it breaks the house rules. Change it and try again."
      case 'BodyEmpty': return 'Write something first.'
      case 'BodyTooLong': return "That's too long. Shorten it and try again."
      case 'PostRejected': return "This post wasn't approved by the moderators."
      case 'CannotBlockTeam': return "Community Team posts can't be blocked. Report it if something is wrong."
      case 'CannotBlockFormerMember': return "Former members can't be blocked. Report it if something is wrong."
      case 'NotModerator': return 'Only Moderators and Admins can do this.'
      case 'CannotReviewOwn': return "You can't review your own post or comment. Another moderator will."
      case 'NotAwaitingReview': return 'Someone has already reviewed this.'
      case 'ChangedDuringReview': return 'The writer changed this while you were reading it. Check the new version.'
      case 'ReasonTooLong': return 'Keep the reason to 500 characters or fewer.'
      case 'TooManyImages': return "That's too many pictures: up to 4 on a post and 1 on a comment."
      case 'ImagesNotDeclared': return 'Tick the box to confirm that any child shown is your own or that you have permission.'
      case 'ImageNotAvailable': return "One of the pictures can't be used any more. Remove it and add it again."
      case 'TypeNotAllowed': return 'Choose a JPEG, PNG or WebP picture.'
      case 'ImageEmpty': return 'That file is empty.'
      case 'ImageTooLarge': return 'Pictures can be up to 10 MB. Choose a smaller one.'
      case 'TooManyPixels': return 'That picture is too big. Choose a smaller one.'
      case 'NotAnImage': return "That file isn't a picture we can use."
      case 'StoreUnavailable': return "Pictures can't be saved right now. Try again soon."
      case 'network': return 'The upload stopped. Check your connection and try again.'
      case 'cancelled': return 'The upload was cancelled.'
      case 'CannotReportOwn': return "You can't report something you wrote."
    }
    if (err.status === 403) return "You can't do that here."
  }
  return friendlyError(err)
}

/** "You've posted a lot in the last hour. You can post again in about 12 minutes." */
export function rateLimitText(retryAfterSeconds: unknown): string {
  const first = "You've posted a lot in the last hour."
  if (typeof retryAfterSeconds !== 'number' || retryAfterSeconds <= 0) return `${first} Take a break and try again later.`
  const minutes = Math.ceil(retryAfterSeconds / 60)
  return `${first} You can post again in ${minutes <= 1 ? 'about a minute' : `about ${minutes} minutes`}.`
}

const DETAIL_TEXT: Record<PersonalDetail, string> = {
  PhoneNumber: 'a phone number',
  EmailAddress: 'an email address',
  StreetAddress: 'a street address',
}

/** "a phone number and an email address" for the personal-details warning. */
export function personalDetailsText(details: unknown): string {
  const known = Array.isArray(details) ? details.filter((d): d is PersonalDetail => typeof d === 'string' && d in DETAIL_TEXT) : []
  const words = [...new Set(known)].map((d) => DETAIL_TEXT[d])
  if (words.length === 0) return 'personal details'
  return words.length === 1 ? words[0] : `${words.slice(0, -1).join(', ')} and ${words.at(-1)}`
}

/** The counter under the text box: "12 of 2,000 characters" or "57 characters too many". */
export function counterText(length: number, max: number): string {
  return length > max
    ? `${(length - max).toLocaleString()} ${length - max === 1 ? 'character' : 'characters'} too many`
    : `${length.toLocaleString()} of ${max.toLocaleString()} characters`
}

/** The address of a post's own page. */
export const postPath = (p: { id: string; communityId: string }) =>
  `/communities/${encodeURIComponent(p.communityId)}/posts/${encodeURIComponent(p.id)}`

export type ContentAction = 'edit' | 'delete' | 'report' | 'block'

/** The ⋯ menu's items: Edit and Delete on your own post or comment; Report and Block on everyone else's. */
/** canBlock: false for Community Team posts, which can be reported but not blocked. */
export function actionsFor(
  isMine: boolean, noun: 'post' | 'comment', authorName: string, canBlock = true,
): { action: ContentAction; label: string }[] {
  if (isMine) return [{ action: 'edit', label: `Edit ${noun}` }, { action: 'delete', label: `Delete ${noun}` }]
  const report = { action: 'report' as const, label: `Report ${noun}` }
  return canBlock ? [report, { action: 'block', label: `Block ${authorName}` }] : [report]
}

/** Likes and comments wait until a post is published. */
export const isPublished = (post: Post) => !post.isPending && !post.isRejected
