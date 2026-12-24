import { render } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { createMemoryRouter, RouterProvider } from 'react-router'
import { AuthProvider } from '../auth/AuthProvider'
import { routes } from '../router'

// The whole app (real routes, guards and stub API) starting at `path`.
export function renderApp(path = '/') {
  const router = createMemoryRouter(routes, { initialEntries: [path] })
  const user = userEvent.setup()
  render(
    <AuthProvider>
      <RouterProvider router={router} />
    </AuthProvider>,
  )
  return { router, user }
}

export const DEMO = { email: 'demo@village.test', password: 'Demo!pass1', displayName: 'Dana' }

/** The dashboard heading for `name`: "Good morning, Dana", "Good afternoon, Dana" or "Good evening, Dana". */
export const greetingFor = (name: string) => new RegExp(`^Good (morning|afternoon|evening), ${name}$`)
