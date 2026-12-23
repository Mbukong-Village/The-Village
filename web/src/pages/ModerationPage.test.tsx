import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { moderationApi } from '../api/moderationApi'
import { stubPostApi, STUB_SLEEP_ID } from '@village/client/api/stubPostApi'
import { ApiError } from '@village/client/api/types'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'
import { FLAGGED_TEXT, signInDemoAs, signInWriter, writerPosts } from '../test/staff'

afterEach(() => vi.restoreAllMocks())

const queue = () => screen.findByRole('list', { name: 'Posts waiting for review' })

describe('Review posts (/moderation)', () => {
  it('tells someone without the role that the page is not for them, and has no Review link', async () => {
    await signInDemo()
    renderApp('/moderation')

    expect(await screen.findByText('This page is for Moderators and Admins.')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'Review' })).not.toBeInTheDocument()
  })

  it('shows Moderators the waiting post with its community, and a Review link in the header', async () => {
    await writerPosts()
    await signInDemoAs('Moderator')
    renderApp('/moderation')

    const item = within(await queue()).getByRole('article', { name: "Wren's post" })
    expect(item).toHaveTextContent(FLAGGED_TEXT)
    expect(item).toHaveTextContent('Flagged by screening')
    expect(within(item).getByRole('link', { name: 'Sleep' })).toHaveAttribute('href', `/communities/${STUB_SLEEP_ID}`)
    expect(screen.getByRole('link', { name: 'Review' })).toHaveAttribute('href', '/moderation')
    expect(screen.queryByRole('link', { name: 'Admin' })).not.toBeInTheDocument()
  })

  it('approves: the post leaves the queue and is published for members', async () => {
    const post = await writerPosts()
    await signInDemoAs('Moderator')
    const { user } = renderApp('/moderation')
    await queue()

    await user.click(screen.getByRole('button', { name: "Approve Wren's post" }))

    expect(await screen.findByRole('status')).toHaveTextContent("Approved. Wren's post is now published in Sleep.")
    expect(screen.getByText('Nothing is waiting for review.')).toBeInTheDocument()
    await signInWriter()
    expect((await stubPostApi.getPost(post.id)).isPending).toBe(false)
  })

  it('rejects with a reason the writer then sees on their post', async () => {
    const post = await writerPosts()
    await signInDemoAs('Moderator')
    const { user } = renderApp('/moderation')
    await queue()

    await user.click(screen.getByRole('button', { name: "Reject Wren's post" }))
    const dialog = screen.getByRole('alertdialog', { name: "Reject Wren's post?" })
    await user.type(within(dialog).getByLabelText('Reason for the writer (optional)'), 'Please reach out to a helpline instead.')
    await user.click(within(dialog).getByRole('button', { name: 'Reject' }))

    expect(await screen.findByRole('status')).toHaveTextContent('Rejected. Only Wren can see the post now, with your reason.')
    await signInWriter()
    const seen = await stubPostApi.getPost(post.id)
    expect(seen.isRejected).toBe(true)
    expect(seen.rejectionReason).toBe('Please reach out to a helpline instead.')
  })

  it('keeps Reject disabled while the reason is too long', async () => {
    await writerPosts()
    await signInDemoAs('Moderator')
    const { user } = renderApp('/moderation')
    await queue()

    await user.click(screen.getByRole('button', { name: "Reject Wren's post" }))
    const dialog = screen.getByRole('alertdialog')
    await user.click(within(dialog).getByLabelText('Reason for the writer (optional)'))
    await user.paste('x'.repeat(501))

    expect(within(dialog).getByText('1 character too many')).toBeInTheDocument()
    expect(within(dialog).getByRole('button', { name: 'Reject' })).toBeDisabled()
  })

  it('when the writer edited it meanwhile, says so and reloads the queue', async () => {
    await writerPosts()
    await signInDemoAs('Admin')
    vi.spyOn(moderationApi, 'approvePost').mockRejectedValueOnce(new ApiError(409, 'ChangedDuringReview'))
    const reviewQueue = vi.spyOn(moderationApi, 'reviewQueue')
    const { user } = renderApp('/moderation')
    await queue()

    await user.click(screen.getByRole('button', { name: "Approve Wren's post" }))

    expect(await screen.findByRole('alert')).toHaveTextContent(
      "We couldn't approve it. The writer changed this post while you were reading it. Check the new version.")
    await waitFor(() => expect(reviewQueue).toHaveBeenCalledTimes(2))
    expect(await queue()).toBeInTheDocument()
  })

  it('shows an error with Try again when the queue fails to load', async () => {
    await signInDemoAs('Moderator')
    vi.spyOn(moderationApi, 'reviewQueue').mockRejectedValueOnce(new ApiError(500, 'server_error'))
    const { user } = renderApp('/moderation')

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't load the posts to review.")
    await user.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByText('Nothing is waiting for review.')).toBeInTheDocument()
  })
})
