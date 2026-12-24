import type { Community } from '@village/client/api/types'
import { AGE_RANGES } from '@village/client/lib/childRules'

// Wording for the Communities area and the Community Detail page.

/** "0–11 months" for '0-11m'; the key itself if it is unknown. */
export const ageRangeLabel = (key: string) => AGE_RANGES.find((r) => r.key === key)?.label ?? key

/** "1 member", "214 members". */
export const memberCountText = (n: number) => `${n.toLocaleString()} ${n === 1 ? 'member' : 'members'}`

/** Monthly: "For parents of children aged 7 months" (or "Expecting"). */
export const monthlyFor = (c: Community) =>
  c.ageLabel === 'Expecting' ? 'For parents who are expecting' : `For parents of children aged ${c.ageLabel}`

/** On every Monthly community's page. */
export const MONTHLY_NOTE = 'You are added automatically as your child grows. If you leave, we will not add you again.'

/** What leaving means, for the confirmation dialog. */
export const leaveExplanation = (c: Community) =>
  c.kind === 'monthly'
    ? `If you leave, we will not add you to ${c.name} again. You can rejoin ${
      c.ageLabel === 'Expecting' ? "while you're expecting" : 'while your child is this age'}.`
    : 'You can join again at any time.'
