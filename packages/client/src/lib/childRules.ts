// Child rules shared by the Child Profile form and the stub API. They match the API's
// AgeCalculationEngine and /family/children validation (api/Api/Journey, Endpoints/FamilyEndpoints.cs).
// Months are counted in UTC, like the API.

export const NICKNAME_MAX = 50
export const MAX_CHILDREN = 10
export const MAX_AGE_MONTHS = 215 // 17 years 11 months
export const MAX_MONTHS_AHEAD = 9
export const HIGHEST_MONTH_GROUP = 35 // Cohorts:HighestMonth default

export const MONTH_NAMES = [
  'January', 'February', 'March', 'April', 'May', 'June',
  'July', 'August', 'September', 'October', 'November', 'December',
]

export interface AgeRangeDef {
  key: string
  label: string
  min: number | null // inclusive months; null for Expecting
  max: number | null
  stageId: number
}

export const AGE_RANGES: AgeRangeDef[] = [
  { key: 'expecting', label: 'Expecting', min: null, max: null, stageId: 1 },
  { key: '0-11m', label: '0–11 months', min: 0, max: 11, stageId: 2 },
  { key: '12-35m', label: '12–35 months', min: 12, max: 35, stageId: 3 },
  { key: '3-5y', label: '3–5 years', min: 36, max: 71, stageId: 4 },
  { key: '6-8y', label: '6–8 years', min: 72, max: 107, stageId: 5 },
  { key: '9-12y', label: '9–12 years', min: 108, max: 155, stageId: 6 },
  { key: '13-17y', label: '13–17 years', min: 156, max: 215, stageId: 7 },
]

/** Completed months of age today (UTC); negative when the month is in the future. */
export function monthsOld(birthYear: number, birthMonth: number, today = new Date()): number {
  return (today.getUTCFullYear() - birthYear) * 12 + (today.getUTCMonth() + 1 - birthMonth)
}

const unit = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`

/** "0 months", "1 month", "1 year", "2 years 3 months". */
export function ageLabel(months: number): string {
  const years = Math.floor(months / 12)
  const rest = months % 12
  if (years === 0) return unit(rest, 'month')
  return rest === 0 ? unit(years, 'year') : `${unit(years, 'year')} ${unit(rest, 'month')}`
}

/** The age range for an age in months (null = expecting), or undefined when 18 or over. */
export function ageRangeFor(months: number | null): AgeRangeDef | undefined {
  if (months === null) return AGE_RANGES[0]
  return AGE_RANGES.find((r) => r.min !== null && r.max !== null && months >= r.min && months <= r.max)
}

/** The Monthly group name for a child: "Expecting", "Month 7", or the age range label; undefined at 18+. */
export function groupNameFor(months: number): string | undefined {
  if (months < 0) return 'Expecting'
  if (months <= HIGHEST_MONTH_GROUP) return `Month ${months}`
  return ageRangeFor(months)?.label
}

export function nicknameError(nickname: string): string | undefined {
  const n = nickname.trim()
  if (!n) return 'Enter a nickname.'
  if (n.length > NICKNAME_MAX) return `Nickname must be ${NICKNAME_MAX} characters or fewer.`
  return undefined
}

/**
 * Checks a birth (or, when expecting, due) month and year. Born: not in the future and under 18.
 * Expecting: after this month and at most 9 months ahead; a baby due this month or earlier is
 * entered as born (that's how the API counts it).
 */
export function birthDateError(
  birthYear: number | undefined, birthMonth: number | undefined, expecting: boolean, today = new Date(),
): string | undefined {
  if (!birthMonth) return expecting ? 'Choose the due month.' : 'Choose the birth month.'
  if (!birthYear) return expecting ? 'Choose the due year.' : 'Choose the birth year.'
  const months = monthsOld(birthYear, birthMonth, today)
  if (expecting) {
    if (months >= 0) return "Due this month or earlier? Switch off 'Expecting a baby' and enter the birth month."
    if (months < -MAX_MONTHS_AHEAD) return `The due date must be within the next ${MAX_MONTHS_AHEAD} months.`
  } else {
    if (months < 0) return "The birth month can't be in the future. Expecting? Switch on 'Expecting a baby'."
    if (months > MAX_AGE_MONTHS) return 'Your child must be under 18.'
  }
  return undefined
}

/** Years offered by the year picker: the last 18 years when born, this year and next when expecting. */
export function yearOptions(expecting: boolean, today = new Date()): number[] {
  const y = today.getUTCFullYear()
  return expecting ? [y, y + 1] : Array.from({ length: 18 }, (_, i) => y - i)
}
