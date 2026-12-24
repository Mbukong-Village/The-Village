// Whether videos may start by themselves: not when the person asked for less motion, nor when their
// browser asks to save data (they tap Play instead).
export const prefersReducedMotion = () => window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false

export const savesData = () => (navigator as Navigator & { connection?: { saveData?: boolean } }).connection?.saveData === true

export const autoplayAllowed = () => !prefersReducedMotion() && !savesData()
