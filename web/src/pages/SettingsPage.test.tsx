import { screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { stubAuthApi } from '@village/client/api/stubAuthApi'
import { STUB_SLEEP_ID, stubPostApi } from '@village/client/api/stubPostApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { ApiError } from '@village/client/api/types'
import { authApi } from '../api/authApi'
import { signInDemo } from '../test/family'
import { DEMO, renderApp } from '../test/renderApp'
import { signInDemoAs, signInWriter, WRITER, writerPosts } from '../test/staff'

let saved: Blob[] = []

beforeEach(() => {
  saved = []
  // jsdom has no object URLs: keep what would have been downloaded instead.
  URL.createObjectURL = vi.fn((blob: Blob) => { saved.push(blob); return 'blob:test' })
  URL.revokeObjectURL = vi.fn()
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
})
afterEach(() => vi.restoreAllMocks())

async function openDeleteDialog(user: ReturnType<typeof renderApp>['user']) {
  await user.click(await screen.findByRole('button', { name: 'Delete my account' }))
  return screen.getByRole('alertdialog', { name: 'Delete your account?' })
}

describe('Settings → Your data', () => {
  it('downloads my data as a JSON file, once an hour', async () => {
    await signInDemo()
    const { user } = renderApp('/settings')

    await user.click(await screen.findByRole('button', { name: 'Download my data' }))
    expect(await screen.findByText('Your data was downloaded as the-village-my-data.json.')).toBeInTheDocument()
    const file = JSON.parse(await saved[0].text())
    expect(file.data.account.email).toBe(DEMO.email)

    await user.click(screen.getByRole('button', { name: 'Download my data' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('You can download your data once an hour. Try again later.')
    expect(saved).toHaveLength(1)
  })

  it('says what goes and what stays, and needs the right password', async () => {
    await signInDemo()
    const { user } = renderApp('/settings')
    const dialog = await openDeleteDialog(user)
    expect(dialog).toHaveTextContent(/Removed: your account/)
    expect(dialog).toHaveTextContent(/Kept: your published posts and comments, shown as "Former member"/)

    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }))
    expect(within(dialog).getByText('Enter your password to delete your account.')).toBeInTheDocument()

    await user.type(within(dialog).getByLabelText(/Your password/), 'wrong-password')
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }))
    expect(await within(dialog).findByText("That password isn't right.")).toBeInTheDocument()

    await user.click(within(dialog).getByRole('button', { name: 'Cancel' }))
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
    expect(await stubAuthApi.getMe()).not.toBeNull()
  })

  it('deletes the account: signed out, a goodbye note, no way back in, and published posts stay as Former member', async () => {
    const post = await writerPosts('Our bedtime routine')
    await signInWriter()
    const { user, router } = renderApp('/settings')
    const dialog = await openDeleteDialog(user)
    await user.type(within(dialog).getByLabelText(/Your password/), WRITER.password)
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }))

    expect(await screen.findByText(/Your account has been deleted\./)).toBeInTheDocument()
    expect(router.state.location.pathname).toBe('/')
    expect(await stubAuthApi.getMe()).toBeNull()
    await expect(stubAuthApi.login(WRITER.email, WRITER.password)).rejects.toBeInstanceOf(ApiError)

    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const kept = await stubPostApi.getPost(post.id)
    expect(kept.author.displayName).toBe('Former member')
    expect(kept.isFormerMember).toBe(true)
  })

  it('explains why an Admin account is refused', async () => {
    await signInDemoAs('Admin')
    const { user } = renderApp('/settings')
    const dialog = await openDeleteDialog(user)
    await user.type(within(dialog).getByLabelText(/Your password/), DEMO.password)
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }))
    expect(await within(dialog).findByText(/Admin accounts can't be deleted here/)).toBeInTheDocument()
  })

  it("keeps the account when the pictures can't be removed", async () => {
    await signInDemo()
    vi.spyOn(authApi, 'deleteAccount').mockRejectedValue(new ApiError(503, 'StorageUnavailable'))
    const { user } = renderApp('/settings')
    const dialog = await openDeleteDialog(user)
    await user.type(within(dialog).getByLabelText(/Your password/), DEMO.password)
    await user.click(within(dialog).getByRole('button', { name: 'Delete my account' }))
    expect(await within(dialog).findByText(/your account hasn't been deleted/)).toBeInTheDocument()
    expect(await stubAuthApi.getMe()).not.toBeNull()
  })
})
