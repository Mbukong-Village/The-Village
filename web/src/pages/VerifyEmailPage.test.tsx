import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { authApi } from '../api/authApi'
import { ApiError } from '@village/client/api/types'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

describe('Verify Email page', () => {
  it('verifies the emailed link once and offers to log in', async () => {
    const verify = vi.spyOn(authApi, 'verifyEmail').mockResolvedValue()
    const { user } = renderApp('/verify-email?userId=u-1&token=t-1')

    expect(await screen.findByRole('heading', { name: 'Email verified' })).toBeInTheDocument()
    expect(verify).toHaveBeenCalledTimes(1)
    expect(verify).toHaveBeenCalledWith('u-1', 't-1')

    await user.click(within(screen.getByRole('main')).getByRole('link', { name: 'Log in' }))
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  it('explains an invalid or expired link', async () => {
    vi.spyOn(authApi, 'verifyEmail').mockRejectedValue(new ApiError(400, 'invalid_link', 'This link is invalid or has expired.'))
    renderApp('/verify-email?userId=u-1&token=old')

    expect(await screen.findByRole('heading', { name: 'We couldn’t verify your email' })).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent('invalid or has expired')
  })

  it('explains a network failure in plain words', async () => {
    vi.spyOn(authApi, 'verifyEmail').mockRejectedValue(new TypeError('Failed to fetch'))
    renderApp('/verify-email?userId=u-1&token=t-1')

    expect(await screen.findByRole('alert')).toHaveTextContent("couldn't reach The Village")
  })

  it('does not call the API for an incomplete link', async () => {
    const verify = vi.spyOn(authApi, 'verifyEmail')
    renderApp('/verify-email?userId=u-1')

    expect(await screen.findByRole('alert')).toHaveTextContent('incomplete')
    expect(verify).not.toHaveBeenCalled()
  })
})
