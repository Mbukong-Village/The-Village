import { screen } from '@testing-library/react'
import type { UserEvent } from '@testing-library/user-event'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { stubFamilyApi } from '@village/client/api/stubFamilyApi'
import { DEMO } from './renderApp'

/** Signs the demo Parent in (before renderApp, so the app starts signed in). */
export const signInDemo = () => stubAuthApi.login(DEMO.email, DEMO.password)

/** Year and month (1–12) for a child `months` old today, in UTC like the app; negative = due. */
export function monthsAgo(months: number) {
  const now = new Date()
  const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - months, 1))
  return { birthYear: d.getUTCFullYear(), birthMonth: d.getUTCMonth() + 1 }
}

export const addChild = (nickname: string, months: number) => stubFamilyApi.addChild({ nickname, ...monthsAgo(months) })

/** Picks the month and year in the Child Profile form. */
export async function pickDate(user: UserEvent, months: number, word: 'Birth' | 'Due' = months < 0 ? 'Due' : 'Birth') {
  const { birthYear, birthMonth } = monthsAgo(months)
  await user.selectOptions(screen.getByLabelText(`${word} month`), String(birthMonth))
  await user.selectOptions(screen.getByLabelText(`${word} year`), String(birthYear))
}
