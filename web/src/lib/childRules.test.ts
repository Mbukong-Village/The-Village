import { describe, expect, it } from 'vitest'
import { ageLabel, ageRangeFor, birthDateError, groupNameFor, monthsOld, nicknameError, yearOptions } from '@village/client/lib/childRules'

const today = new Date(Date.UTC(2026, 5, 15)) // 15 June 2026

describe('childRules', () => {
  it('counts calendar months in UTC, so a child born this month is 0 months', () => {
    expect(monthsOld(2026, 6, today)).toBe(0)
    expect(monthsOld(2025, 6, today)).toBe(12)
    expect(monthsOld(2026, 9, today)).toBe(-3)
  })

  it.each([
    [0, '0 months'], [1, '1 month'], [11, '11 months'], [12, '1 year'], [13, '1 year 1 month'], [27, '2 years 3 months'],
  ])('labels %i months as "%s"', (months, label) => expect(ageLabel(months)).toBe(label))

  it.each([
    [null, 'expecting'], [0, '0-11m'], [11, '0-11m'], [12, '12-35m'], [35, '12-35m'], [36, '3-5y'], [71, '3-5y'],
    [72, '6-8y'], [107, '6-8y'], [108, '9-12y'], [155, '9-12y'], [156, '13-17y'], [215, '13-17y'],
  ])('puts %s months in %s, like the API', (months, key) => expect(ageRangeFor(months)?.key).toBe(key))

  it('has no range at 18', () => expect(ageRangeFor(216)).toBeUndefined())

  it('names Monthly groups up to Month 35, then by age range', () => {
    expect(groupNameFor(-2)).toBe('Expecting')
    expect(groupNameFor(7)).toBe('Month 7')
    expect(groupNameFor(35)).toBe('Month 35')
    expect(groupNameFor(36)).toBe('3–5 years')
    expect(groupNameFor(216)).toBeUndefined()
  })

  it('checks nicknames after trimming', () => {
    expect(nicknameError('   ')).toBe('Enter a nickname.')
    expect(nicknameError(' Bean ')).toBeUndefined()
    expect(nicknameError('a'.repeat(50))).toBeUndefined()
    expect(nicknameError('a'.repeat(51))).toMatch(/50 characters or fewer/)
  })

  it('checks a birth month: not in the future, under 18', () => {
    expect(birthDateError(2026, 6, false, today)).toBeUndefined()
    expect(birthDateError(2008, 7, false, today)).toBeUndefined() // 17 years 11 months
    expect(birthDateError(2008, 6, false, today)).toBe('Your child must be under 18.')
    expect(birthDateError(2026, 7, false, today)).toMatch(/can't be in the future/)
    expect(birthDateError(undefined, undefined, false, today)).toBe('Choose the birth month.')
    expect(birthDateError(undefined, 3, false, today)).toBe('Choose the birth year.')
  })

  it('checks a due month: after this month, at most 9 months ahead', () => {
    expect(birthDateError(2026, 7, true, today)).toBeUndefined()
    expect(birthDateError(2027, 3, true, today)).toBeUndefined() // 9 months ahead
    expect(birthDateError(2027, 4, true, today)).toMatch(/within the next 9 months/)
    expect(birthDateError(2026, 6, true, today)).toMatch(/Switch off 'Expecting a baby'/)
    expect(birthDateError(undefined, undefined, true, today)).toBe('Choose the due month.')
  })

  it('offers 18 past years when born, and this year and next when expecting', () => {
    expect(yearOptions(false, today)).toHaveLength(18)
    expect(yearOptions(false, today)[0]).toBe(2026)
    expect(yearOptions(false, today).at(-1)).toBe(2009)
    expect(yearOptions(true, today)).toEqual([2026, 2027])
  })
})
