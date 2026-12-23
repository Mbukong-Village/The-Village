import type { GroupMove } from '@village/client/api/types'

// Wording for the Family Dashboard.

/** "Good morning" / "Good afternoon" / "Good evening", by the device's clock. */
export function greeting(now = new Date()): string {
  const h = now.getHours()
  return h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'
}

const longDate = new Intl.DateTimeFormat(undefined, { day: 'numeric', month: 'long', timeZone: 'UTC' })

/** "this month" when the date is in the current month (UTC), otherwise "on 1 May". */
function when(movedOn: string, now = new Date()): string {
  const d = new Date(`${movedOn}T00:00:00Z`)
  return d.getUTCFullYear() === now.getUTCFullYear() && d.getUTCMonth() === now.getUTCMonth()
    ? 'this month'
    : `on ${longDate.format(d)}`
}

export function describeMove(m: GroupMove): string {
  if (m.from && m.to) return `You moved to ${m.to} ${when(m.movedOn)}`
  if (m.to) return `You joined ${m.to} ${when(m.movedOn)}`
  return `You left ${m.from} ${when(m.movedOn)}`
}

