import { screen, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { stubAuthApi, stubSignedInUser } from '@village/client/api/stubAuthApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_SLEEP_ID, stubHandToFormerMember, stubPostApi } from '@village/client/api/stubPostApi'
import { postPath } from '@village/client/lib/postText'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'
import { signInWriter, writerPosts } from '../test/staff'

// Wren writes a post and a comment, then deletes her account: they are handed to "Former member".
async function wrenLeaves() {
  const post = await writerPosts('Our bedtime routine')
  await signInWriter()
  await stubPostApi.addComment(post.id, { body: 'It took two weeks' })
  stubHandToFormerMember(stubSignedInUser()!.id)
  await stubAuthApi.logout()
  return post
}

describe('Former member', () => {
  it("shows a deleted account's post as Former member, with Report but no Block", async () => {
    await wrenLeaves()
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}`)

    const feed = await screen.findByRole('region', { name: 'Posts' })
    const card = (await within(feed).findAllByRole('article')).find((a) => a.textContent?.includes('Our bedtime routine'))!
    expect(within(card).getByRole('heading', { level: 3 })).toHaveTextContent('Former member')
    expect(card).not.toHaveTextContent('Wren')

    await user.click(within(card).getByRole('button', { name: /^More actions for/ }))
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Report post'])
  })

  it('shows their comment as Former member on the post page, with Report but no Block', async () => {
    const post = await wrenLeaves()
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { user } = renderApp(postPath(post))

    const comment = await screen.findByRole('button', { name: "More actions for Former member's comment" })
    expect(screen.queryByText(/Wren/)).not.toBeInTheDocument()
    await user.click(comment)
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Report comment'])
  })

  it('refuses to block a former member, as the API does', async () => {
    const post = await wrenLeaves()
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    await expect(stubPostApi.blockAuthor(post.id)).rejects.toMatchObject({ title: 'CannotBlockFormerMember' })
  })
})
