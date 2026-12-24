import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, beforeEach } from 'vitest'

// Each test starts with a fresh stub database (only the demo user) and an empty page.
beforeEach(() => localStorage.clear())
afterEach(() => cleanup())
