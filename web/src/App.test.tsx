import { screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { authApi } from './api/authApi'
import { DEMO, greetingFor, renderApp } from './test/renderApp'

async function logIn(user: ReturnType<typeof renderApp>['user'], email: string, password: string) {
  await user.type(await screen.findByLabelText('Email'), email)
  await user.type(screen.getByLabelText('Password'), password)
  await user.click(screen.getByRole('button', { name: 'Log in' }))
}

describe('signing in and out', () => {
  it('sends signed-out visitors to the login page', async () => {
    renderApp('/home')
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  it('logs in to the video feed on Home, with the family dashboard a link away', async () => {
    const { user, router } = renderApp('/login')
    await logIn(user, DEMO.email, DEMO.password)
    expect(await screen.findByRole('heading', { name: 'Videos from your communities' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/home')

    await user.click(screen.getByRole('link', { name: 'Family' }))
    expect(await screen.findByRole('heading', { name: greetingFor(DEMO.displayName) })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/dashboard')
  })

  it('shows a friendly message for a wrong password', async () => {
    const { user } = renderApp('/login')
    await logIn(user, DEMO.email, 'Wrong!pass1')
    expect(await screen.findByRole('alert')).toHaveTextContent("That email and password don't match")
  })

  it('locks the account after five failed attempts', async () => {
    const { user } = renderApp('/login')
    await logIn(user, DEMO.email, 'Wrong!pass1')
    for (let i = 0; i < 4; i++) await user.click(screen.getByRole('button', { name: 'Log in' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('locked for 15 minutes')
  })

  it('logs out back to the login page', async () => {
    const { user } = renderApp('/login')
    await logIn(user, DEMO.email, DEMO.password)
    await screen.findByRole('heading', { name: 'Videos from your communities' })
    await user.click(screen.getByRole('link', { name: 'Family' }))
    await user.click(await screen.findByRole('button', { name: 'Log out' }))
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  it('returns to the page the user wanted after logging in', async () => {
    const { user, router } = renderApp('/profile-setup')
    await logIn(user, DEMO.email, DEMO.password)
    expect(await screen.findByRole('heading', { name: 'Edit your profile' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/profile-setup')
  })

  it('checks fields before submitting and focuses the first problem', async () => {
    const { user } = renderApp('/login')
    await user.click(await screen.findByRole('button', { name: 'Log in' }))
    expect(screen.getByText('Enter your email address.')).toBeInTheDocument()
    expect(screen.getByText('Enter your password.')).toBeInTheDocument()
    expect(screen.getByLabelText('Email')).toHaveFocus()
    expect(screen.getByLabelText('Email')).toHaveAttribute('aria-invalid', 'true')
  })
})

describe('registration and profile setup', () => {
  async function fillRegister(user: ReturnType<typeof renderApp>['user'], email: string, dob: string) {
    await user.type(await screen.findByLabelText('Email'), email)
    await user.type(screen.getByLabelText('Password'), 'Str0ng!pass')
    await user.type(screen.getByLabelText('Confirm password'), 'Str0ng!pass')
    await user.type(screen.getByLabelText('Date of birth'), dob)
    await user.click(screen.getByRole('radio', { name: /Parent/ }))
    await user.click(screen.getByRole('button', { name: 'Create account' }))
  }

  it('refuses children under 10 with a helpful message', async () => {
    const { user } = renderApp('/register')
    const dob = new Date(Date.now() - 5 * 365 * 24 * 3600 * 1000).toISOString().slice(0, 10)
    await fillRegister(user, 'kid@village.test', dob)
    expect(screen.getByText(/A parent can add them after signing up/)).toBeInTheDocument()
  })

  it('explains when the email is already registered', async () => {
    const { user } = renderApp('/register')
    await fillRegister(user, DEMO.email, '1990-01-01')
    expect(await screen.findByText(/already exists\. Try logging in instead/)).toBeInTheDocument()
  })

  it('registers, signs the new user straight in, then goes through profile setup to the family dashboard', async () => {
    const { user, router } = renderApp('/register')
    await fillRegister(user, 'new@village.test', '1990-01-01')
    expect(await screen.findByRole('heading', { name: 'Set up your profile' })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/profile-setup')
    expect(screen.queryByText(/Check your email/)).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('First name'), 'Nia')
    await user.type(screen.getByLabelText('Last name'), 'Okafor')
    await user.type(screen.getByLabelText('Display name'), 'Nia O')
    await user.click(screen.getByRole('button', { name: 'Save and continue' }))
    expect(await screen.findByRole('heading', { name: greetingFor('Nia O') })).toBeInTheDocument()
  })
})

describe('registration when the email must be verified', () => {
  afterEach(() => vi.restoreAllMocks())

  async function register(user: ReturnType<typeof renderApp>['user']) {
    await user.type(await screen.findByLabelText('Email'), 'verify@village.test')
    await user.type(screen.getByLabelText('Password'), 'Str0ng!pass')
    await user.type(screen.getByLabelText('Confirm password'), 'Str0ng!pass')
    await user.type(screen.getByLabelText('Date of birth'), '1990-01-01')
    await user.click(screen.getByRole('radio', { name: /Parent/ }))
    await user.click(screen.getByRole('button', { name: 'Create account' }))
  }

  it('asks the user to check their email and does not sign them in', async () => {
    vi.spyOn(authApi, 'register').mockResolvedValue({ id: 'x', status: 'pending_verification' })
    const login = vi.spyOn(authApi, 'login')
    const { user } = renderApp('/register')
    await register(user)
    expect(await screen.findByRole('heading', { name: 'Check your email' })).toBeInTheDocument()
    expect(login).not.toHaveBeenCalled()
  })

  it('points to the login page when signing in after sign-up fails', async () => {
    vi.spyOn(authApi, 'register').mockResolvedValue({ id: 'x', status: 'active' })
    vi.spyOn(authApi, 'login').mockRejectedValue(new Error('offline'))
    const { user } = renderApp('/register')
    await register(user)
    expect(await screen.findByRole('heading', { name: 'Your account is ready' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Go to log in' })).toHaveAttribute('href', '/login')
  })
})

describe('password reset', () => {
  it('gives the same answer for an unknown email', async () => {
    const { user } = renderApp('/forgot-password')
    await user.type(await screen.findByLabelText('Email'), 'nobody@village.test')
    await user.click(screen.getByRole('button', { name: 'Send reset link' }))
    expect(await screen.findByRole('status')).toHaveTextContent('If there’s an account for nobody@village.test')
  })

  it('resets the password with the emailed link, which then stops working', async () => {
    const first = renderApp('/forgot-password')
    await first.user.type(await screen.findByLabelText('Email'), DEMO.email)
    await first.user.click(screen.getByRole('button', { name: 'Send reset link' }))
    await screen.findByRole('status')
    const db = JSON.parse(localStorage.getItem('village.stub-db')!)
    const token = Object.keys(db.resetTokens)[0]
    const link = `/reset-password?email=${encodeURIComponent(DEMO.email)}&token=${token}`

    const { user } = first
    await first.router.navigate(link)
    await user.type(await screen.findByLabelText('New password'), 'N3w!passw0rd')
    await user.type(screen.getByLabelText('Confirm new password'), 'N3w!passw0rd')
    await user.click(screen.getByRole('button', { name: 'Save new password' }))
    expect(await screen.findByRole('heading', { name: 'Password changed' })).toBeInTheDocument()

    await first.router.navigate('/forgot-password') // leave, then open the same link again
    await screen.findByRole('heading', { name: 'Reset your password' })
    await first.router.navigate(link)
    await user.type(await screen.findByLabelText('New password'), 'An0ther!pass')
    await user.type(screen.getByLabelText('Confirm new password'), 'An0ther!pass')
    await user.click(screen.getByRole('button', { name: 'Save new password' }))
    expect(await screen.findByRole('heading', { name: 'This link doesn’t work' })).toBeInTheDocument()
  })

  it('explains an incomplete link', async () => {
    renderApp('/reset-password?email=demo%40village.test')
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent('invalid, incomplete or has expired'))
  })
})

describe('when the API cannot be reached', () => {
  afterEach(() => vi.restoreAllMocks())

  it('says so with Try again, instead of showing the login page', async () => {
    vi.spyOn(authApi, 'getMe').mockRejectedValueOnce(new TypeError('Failed to fetch'))
    const { user } = renderApp('/home')

    expect(await screen.findByRole('heading', { name: "We can't reach The Village" })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Log in' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })
})
