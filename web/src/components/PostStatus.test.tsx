import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { moderationApi } from '../api/moderationApi'
import { STUB_SLEEP_ID } from '@village/client/api/stubPostApi'
import { renderApp } from '../test/renderApp'
import { signInDemoAs, signInWriter, writerPosts } from '../test/staff'
import { stubAuthApi } from '@village/client/api/stubAuthApi'

// What the writer sees after review, and how members see Community Team posts.
describe('Post status', () => {
  async function rejected(reason?: string) {
    const post = await writerPosts()
    await signInDemoAs('Moderator')
    const { items } = await moderationApi.reviewQueue()
    await moderationApi.rejectPost(post.id, items.find((i) => i.id === post.id)!.submittedAt, reason)
    await stubAuthApi.logout()
    await signInWriter()
    return post
  }

  it('shows the writer "Not approved" with the reason, without likes or comments', async () => {
    const post = await rejected('Please contact a helpline.')
    renderApp(`/communities/${STUB_SLEEP_ID}/posts/${post.id}`)

    const article = (await screen.findAllByRole('article'))[0]
    expect(article).toHaveTextContent('Not approved')
    expect(article).toHaveTextContent("A moderator didn't approve this post, so only you can see it.")
    expect(article).toHaveTextContent('Reason: Please contact a helpline.')
    expect(within(article).queryByRole('button', { name: /^Like/ })).not.toBeInTheDocument()
    expect(await screen.findByText('Comments open once a moderator approves this post.')).toBeInTheDocument()
  })

  it('sends a rejected post back for review when the writer edits it', async () => {
    const post = await rejected()
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}/posts/${post.id}`)
    const article = (await screen.findAllByRole('article'))[0]
    expect(article).not.toHaveTextContent('Reason:')

    await user.click(within(article).getByRole('button', { name: "More actions for Wren's post" }))
    await user.click(screen.getByRole('menuitem', { name: 'Edit post' }))
    const box = screen.getByRole('textbox', { name: 'Edit your post' })
    await user.clear(box)
    await user.type(box, 'Rough week. How do you all cope with no sleep?')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Awaiting review')).toBeInTheDocument()
    expect(screen.queryByText('Not approved')).not.toBeInTheDocument()
  })

  it('shows Community Team posts with a Team badge and only Report in their menu', async () => {
    await signInDemoAs('Admin')
    await moderationApi.publishTeamPost(STUB_SLEEP_ID, 'Welcome to Sleep!')
    const { stubCommunityApi } = await import('@village/client/api/stubCommunityApi')
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)

    const card = await screen.findByRole('article', { name: 'Community Team' })
    expect(within(card).getByText('Team')).toBeInTheDocument()
    await user.click(within(card).getByRole('button', { name: "More actions for Community Team's post" }))
    expect(screen.getByRole('menuitem', { name: 'Report post' })).toBeInTheDocument()
    expect(screen.queryByRole('menuitem', { name: /^Block/ })).not.toBeInTheDocument()
  })
})
