import { describe, expect, it } from 'vitest'
import { COMMENT_MAX, POST_MAX, cleanText, screen, textLength, textProblem } from '@village/client/lib/postRules'

// The same cases as the API's PostingRulesTests and ContentScreeningTests, so the composer and the
// stub agree with the server.
describe('postRules', () => {
  it.each([
    ['  \n Hello there \t\n', 'Hello there'],
    ['one\r\ntwo\rthree', 'one\ntwo\nthree'],
    ['<b>Hi</b> there', 'Hi there'],
    ['<script>alert(1)</script>', 'alert(1)'],
    ['before<!-- hidden -->after', 'beforeafter'],
    ['a\tb\u0000\u0007c', 'a\tbc'],
  ])('cleans %j to plain text', (raw, expected) => expect(cleanText(raw)).toBe(expected))

  it.each(['3 < 5 and 7 > 2', 'love you <3', 'Visit https://example.org/a?b=1&c=2 for more', '&lt;b&gt; stays as typed'])(
    'keeps text that only looks like markup: %j', (raw) => expect(cleanText(raw)).toBe(raw))

  it('counts characters like the API, so an emoji counts once', () => {
    expect(textLength('😀😀')).toBe(2)
    expect(textProblem('😀'.repeat(COMMENT_MAX), COMMENT_MAX)).toBeUndefined()
    expect(textProblem('😀'.repeat(COMMENT_MAX + 1), COMMENT_MAX)).toBe('BodyTooLong')
  })

  it('needs 1 to the maximum number of characters', () => {
    expect(textProblem('', POST_MAX)).toBe('BodyEmpty')
    expect(textProblem(cleanText('<p></p> <br/>'), POST_MAX)).toBe('BodyEmpty')
    expect(textProblem('a', POST_MAX)).toBeUndefined()
    expect(textProblem('a'.repeat(POST_MAX), POST_MAX)).toBeUndefined()
    expect(textProblem('a'.repeat(POST_MAX + 1), POST_MAX)).toBe('BodyTooLong')
  })

  it.each([
    ['Any tips for getting a 7-month-old to nap?', 'passed'],
    ['It took us 2 kids all the way to figure this out.', 'passed'],
    ['I made a milkshake the babysitter loved.', 'passed'],
    ['Want to BUY FOLLOWERS cheap?', 'blocked'],
    ['buy\n  followers here', 'blocked'],
    ["Sometimes I worry I'll Shake the baby when I'm this tired.", 'flagged'],
    ['shake the baby and buy followers', 'blocked'],
  ])('screens %j as %s', (text, verdict) => expect(screen(text).verdict).toBe(verdict))

  it.each([
    ['Call me on +1 (555) 123-4567', ['PhoneNumber']],
    ['my number is 07700 900123', ['PhoneNumber']],
    ['email me at dana.smith+kids@example.co.uk', ['EmailAddress']],
    ["We're at 12 Oak Street if anyone wants the crib", ['StreetAddress']],
    ['Pick up from 221B Baker St.', ['StreetAddress']],
    ['Send it to PO Box 1234', ['StreetAddress']],
    ['12 Oak Street, 555-123-4567, me@example.com', ['PhoneNumber', 'EmailAddress', 'StreetAddress']],
    ['Born 12/03/2025, now 9 months', []],
    ['We spent $1,250 on the stroller', []],
    ['Order 123456 arrived', []],
  ])('finds personal details in %j', (text, details) => expect(screen(text).personalDetails).toEqual(details))
})
