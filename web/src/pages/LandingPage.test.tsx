import { act, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { DEMO, greetingFor, renderApp } from '../test/renderApp'
import { SLIDE_MS, slides } from './landingContent'

afterEach(() => vi.useRealTimers())

const activeTitle = () =>
  screen.getAllByTestId('slide').find((s) => s.dataset.active === 'true')?.querySelector('.slide-title')?.textContent

describe('Landing page', () => {
  it('greets signed-out visitors with one steady heading for screen readers', async () => {
    renderApp('/')
    expect(await screen.findByRole('heading', { level: 1, name: /It takes a village\./ })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Parents' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Mentors' })).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Specialists' })).toBeInTheDocument()
  })

  it('rotates through the three headlines', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    renderApp('/')
    await screen.findByRole('heading', { level: 1 })
    expect(activeTitle()).toBe(slides[0].title)

    act(() => vi.advanceTimersByTime(SLIDE_MS))
    expect(activeTitle()).toBe(slides[1].title)
    act(() => vi.advanceTimersByTime(SLIDE_MS))
    expect(activeTitle()).toBe(slides[2].title)
    act(() => vi.advanceTimersByTime(SLIDE_MS))
    expect(activeTitle()).toBe(slides[0].title)
  })

  it('lets visitors pick a headline with the indicators', async () => {
    const { user } = renderApp('/')
    await user.click(await screen.findByRole('button', { name: 'Show headline 3 of 3' }))
    expect(activeTitle()).toBe(slides[2].title)
    expect(screen.getByRole('button', { name: 'Show headline 3 of 3' })).toHaveAttribute('aria-current', 'true')
  })

  it('“Join the village” opens registration', async () => {
    const { user } = renderApp('/')
    await user.click(await screen.findByRole('link', { name: 'Join the village' }))
    expect(await screen.findByRole('heading', { name: 'Create your account' })).toBeInTheDocument()
  })

  it('“Log in” opens the login page', async () => {
    const { user } = renderApp('/')
    await screen.findByRole('heading', { level: 1 })
    await user.click(screen.getAllByRole('link', { name: 'Log in' })[0])
    expect(await screen.findByRole('heading', { name: 'Log in' })).toBeInTheDocument()
  })

  it('sends signed-in visitors straight to Home', async () => {
    const { user, router } = renderApp('/login')
    await user.type(await screen.findByLabelText('Email'), DEMO.email)
    await user.type(screen.getByLabelText('Password'), DEMO.password)
    await user.click(screen.getByRole('button', { name: 'Log in' }))
    await screen.findByRole('heading', { name: greetingFor(DEMO.displayName) })

    await act(() => router.navigate('/'))
    expect(await screen.findByRole('heading', { name: greetingFor(DEMO.displayName) })).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/home')
  })
})
