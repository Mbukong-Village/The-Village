import { describe, expect, it } from 'vitest'
import { ApiError } from '@village/client/api/types'
import { commentCountText, counterText, likeCountText, personalDetailsText, postError, rateLimitText, timeAgo } from '@village/client/lib/postText'

const NOW = Date.parse('2026-12-08T12:00:00Z')
const ago = (ms: number) => new Date(NOW - ms).toISOString()

describe('timeAgo', () => {
  it.each([
    [0, 'just now'],
    [59_000, 'just now'],
    [60_000, '1 minute ago'],
    [59 * 60_000, '59 minutes ago'],
    [3_600_000, '1 hour ago'],
    [23 * 3_600_000, '23 hours ago'],
    [24 * 3_600_000, '1 day ago'],
    [6 * 24 * 3_600_000, '6 days ago'],
  ])('%i ms ago is "%s"', (ms, text) => expect(timeAgo(ago(ms), NOW)).toBe(text))

  it('shows the date after a week', () => expect(timeAgo('2026-11-20T12:00:00Z', NOW)).toBe('20 Nov 2026'))

  it('treats a time slightly in the future as just now', () => expect(timeAgo(ago(-5000), NOW)).toBe('just now'))
})

describe('counts', () => {
  it('uses the singular for one', () => {
    expect(likeCountText(1)).toBe('1 like')
    expect(likeCountText(0)).toBe('0 likes')
    expect(commentCountText(1)).toBe('1 comment')
    expect(commentCountText(4)).toBe('4 comments')
  })
})

describe('postError', () => {
  it('explains post codes in plain language', () => {
    expect(postError(new ApiError(404, 'PostNotFound'))).toBe("This post isn't available any more.")
    expect(postError(new ApiError(403, 'NotAuthor'))).toBe('Only the person who wrote this can change it.')
  })

  it("never blames a Parent account for another 403", () =>
    expect(postError(new ApiError(403, 'Whatever'))).toBe("You can't do that here."))
})

describe('composer wording', () => {
  it('counts characters and says how many are too many', () => {
    expect(counterText(0, 2000)).toBe('0 of 2,000 characters')
    expect(counterText(2000, 2000)).toBe('2,000 of 2,000 characters')
    expect(counterText(2001, 2000)).toBe('1 character too many')
    expect(counterText(2057, 2000)).toBe('57 characters too many')
  })

  it('names the personal details found', () => {
    expect(personalDetailsText(['PhoneNumber'])).toBe('a phone number')
    expect(personalDetailsText(['PhoneNumber', 'EmailAddress', 'StreetAddress']))
      .toBe('a phone number, an email address and a street address')
    expect(personalDetailsText(['Unknown'])).toBe('personal details')
    expect(personalDetailsText(undefined)).toBe('personal details')
  })

  it('says when posting opens again', () => {
    expect(rateLimitText(30)).toBe("You've posted a lot in the last hour. You can post again in about a minute.")
    expect(rateLimitText(700)).toBe("You've posted a lot in the last hour. You can post again in about 12 minutes.")
    expect(rateLimitText(undefined)).toBe("You've posted a lot in the last hour. Take a break and try again later.")
    expect(postError(new ApiError(429, 'RateLimited', undefined, {}, { retryAfterSeconds: 120 })))
      .toBe("You've posted a lot in the last hour. You can post again in about 2 minutes.")
  })
})
