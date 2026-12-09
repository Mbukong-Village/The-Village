import type { PersonalDetail } from '../api/types'

// Post and comment text rules, the same as the API's (api/Api/Posting/PostingRules.cs and
// ContentScreening.cs). The composer uses them for its counter; the stub uses them to answer like the API.

export const POST_MAX = 2000
export const COMMENT_MAX = 1000

/** Characters as the API counts them (code points), so an emoji counts once. */
export const textLength = (text: string) => [...text].length

/**
 * Plain text only: line endings become \n, HTML tags and comments are removed, control characters
 * other than newline and tab are dropped, then it's trimmed. "3 < 5" and "<3" stay as typed.
 */
export function cleanText(raw: string): string {
  let text = raw.replace(/\r\n?/g, '\n')
  text = text.replace(/<!--[\s\S]*?-->/g, '')
  text = text.replace(/<\/?[A-Za-z!][^<>]*>/g, '')
  // eslint-disable-next-line no-control-regex
  text = text.replace(/[\u0000-\u0008\u000B-\u001F\u007F-\u009F]/g, '')
  return text.trim()
}

export type TextProblem = 'BodyEmpty' | 'BodyTooLong'

export function textProblem(cleaned: string, max: number): TextProblem | undefined {
  const length = textLength(cleaned)
  return length === 0 ? 'BodyEmpty' : length > max ? 'BodyTooLong' : undefined
}

// The stand-in screen's default term lists (appsettings.json "Screening").
const BLOCKED = ['buy followers', 'crypto giveaway', 'click here to win']
const FLAGGED = ['kill myself', 'hurt myself', 'hurt my baby', 'shake the baby', 'end it all']

const termPattern = (terms: string[]) =>
  new RegExp(
    `(?<![\\p{L}\\p{N}])(?:${terms.map((t) => t.trim().split(/\s+/).map((w) => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('\\s+')).join('|')})(?![\\p{L}\\p{N}])`,
    'iu',
  )
const blocked = termPattern(BLOCKED)
const flagged = termPattern(FLAGGED)

const PHONE = /(?<![\d\w])\+?\d(?:[\s().-]{0,2}\d){9,14}(?!\d)/
const EMAIL = /[A-Z0-9._%+-]+@[A-Z0-9-]+(?:\.[A-Z0-9-]+)*\.[A-Z]{2,}/i
// A house number, one to three capitalised words, then a street word in any case: "12 Oak Street",
// "221B Baker St". The capitals keep "2 kids all the way" from matching, so the street words get their
// own either-case letters instead of the i flag.
const STREET_WORDS = ['street', 'st', 'avenue', 'ave', 'road', 'rd', 'lane', 'ln', 'drive', 'dr', 'boulevard', 'blvd',
  'court', 'ct', 'way', 'place', 'pl', 'close', 'crescent', 'terrace', 'parkway', 'pkwy', 'highway', 'hwy']
const anyCase = (word: string) => [...word].map((c) => `[${c.toUpperCase()}${c}]`).join('')
const STREET = new RegExp(`(?<!\\w)\\d{1,5}[A-Za-z]?\\s+(?:[A-Z][\\w'.-]*\\s+){1,3}(?:${STREET_WORDS.map(anyCase).join('|')})\\b`)
const PO_BOX = /\bP\.?\s?O\.?\s+Box\s+\d+/i

export type Verdict = 'passed' | 'flagged' | 'blocked'

export function screen(text: string): { verdict: Verdict; personalDetails: PersonalDetail[] } {
  const verdict: Verdict = blocked.test(text) ? 'blocked' : flagged.test(text) ? 'flagged' : 'passed'
  const personalDetails: PersonalDetail[] = []
  if (PHONE.test(text)) personalDetails.push('PhoneNumber')
  if (EMAIL.test(text)) personalDetails.push('EmailAddress')
  if (STREET.test(text) || PO_BOX.test(text)) personalDetails.push('StreetAddress')
  return { verdict, personalDetails }
}
