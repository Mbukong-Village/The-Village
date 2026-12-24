import { describe, expect, it } from 'vitest'
import { ageOn, isEmail, isStrongPassword, passwordRules } from '@village/client/lib/rules'
import { confirmError, dateOfBirthError, emailError, newPasswordError } from '@village/client/lib/validators'

describe('password rules (match the API)', () => {
  it.each(['Str0ng!pass', 'Demo!pass1', 'A1!aaaaa'])('accepts %s', (p) => expect(isStrongPassword(p)).toBe(true))
  it.each([
    ['short', 'too short'],
    ['alllowercase1!', 'no uppercase'],
    ['ALLUPPERCASE1!', 'no lowercase'],
    ['NoDigitsHere!', 'no digit'],
    ['NoSymbols123', 'no symbol'],
  ])('rejects %s (%s)', (p) => expect(isStrongPassword(p)).toBe(false))

  it('reports each rule separately for the checklist', () => {
    const met = passwordRules.filter((r) => r.test('abcdefgh')).map((r) => r.id)
    expect(met).toEqual(['length', 'lower'])
  })
})

describe('ageOn', () => {
  const today = new Date(2026, 11, 6) // 6 Dec 2026
  it('counts a birthday that is today', () => expect(ageOn('2016-12-06', today)).toBe(10))
  it('does not count a birthday tomorrow', () => expect(ageOn('2016-12-07', today)).toBe(9))
})

describe('field validators', () => {
  it('checks email presence and format', () => {
    expect(emailError('')).toBe('Enter your email address.')
    expect(emailError('ann@')).toBe('Enter an email like name@example.com.')
    expect(emailError('ann@example.com')).toBeUndefined()
    expect(isEmail(' ann@example.com ')).toBe(true)
  })

  it('refuses children under 10 and future dates', () => {
    const nineYearsAgo = new Date()
    nineYearsAgo.setFullYear(nineYearsAgo.getFullYear() - 9)
    expect(dateOfBirthError(nineYearsAgo.toISOString().slice(0, 10))).toMatch(/under 10/)
    expect(dateOfBirthError('2999-01-01')).toMatch(/future/)
    expect(dateOfBirthError('1990-01-01')).toBeUndefined()
  })

  it('checks new and confirmed passwords', () => {
    expect(newPasswordError('weak')).toMatch(/every rule/)
    expect(confirmError('Str0ng!pass', 'Str0ng!pas')).toBe("The passwords don't match.")
    expect(confirmError('Str0ng!pass', 'Str0ng!pass')).toBeUndefined()
  })
})
