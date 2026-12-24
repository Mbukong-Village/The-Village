import { screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { postApi } from '../api/postApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import {
  STUB_BUSY_POST_ID, STUB_HOUSE_RULES, STUB_LOCKED_POST_ID, STUB_SLEEP_ID, stubPostApi, stubReports,
} from '@village/client/api/stubPostApi'
import { ApiError, type PostLike } from '@village/client/api/types'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'

afterEach(() => vi.restoreAllMocks())

const POST = 'stub-post-sleep-02' // Jordan's, edited, 4 comments
const path = (postId = POST, community = STUB_SLEEP_ID) => `/communities/${community}/posts/${postId}`
const comments = () => within(screen.getByRole('region', { name: 'Comments' })).queryAllByRole('article')
const postArticle = () => screen.getAllByRole('article')[0]

// Dana, a member of Sleep who has agreed to the house rules, on a post's page.
async function open(postId = POST, { member = true, agreed = true } = {}) {
  await signInDemo()
  if (member) await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
  if (agreed && member) await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
  const app = renderApp(path(postId))
  return app
}
const loaded = async () => { await screen.findByRole('heading', { level: 1, name: /'s post in Sleep$/ }); await screen.findByRole('region', { name: 'Comments' }) }

describe('Post Detail', () => {
  it('opens from the comment count on a feed card', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { user, router } = renderApp(`/communities/${STUB_SLEEP_ID}`)

    await screen.findAllByRole('article')
    await user.click(screen.getByRole('link', { name: "4 comments on Jordan's post" }))

    expect(router.state.location.pathname).toBe(path())
    expect(await screen.findByRole('heading', { level: 1, name: "Jordan's post in Sleep" })).toBeInTheDocument()
  })

  it('shows the whole post, Edited, its counts and its comments oldest first', async () => {
    await open()
    await loaded()

    expect(postArticle()).toHaveTextContent('White noise has been a lifesaver for us. (3)')
    expect(postArticle()).toHaveTextContent('Edited')
    expect(postArticle()).toHaveTextContent('6 likes')
    expect(postArticle()).toHaveTextContent('4 comments')
    await waitFor(() => expect(comments()).toHaveLength(4))
    expect(comments().map((c) => c.querySelector('.post-body')!.textContent))
      .toEqual(['Same here! (1)', 'This worked for us too. (2)', 'Thanks for sharing. (3)', 'Hang in there, it gets better. (4)'])
    expect(screen.getByRole('link', { name: '← Sleep' })).toHaveAttribute('href', `/communities/${STUB_SLEEP_ID}`)
    expect(document.body.textContent).not.toMatch(/@|stub-author/)
  })

  it('loads 50 comments, then the rest, moving focus to the first new one', async () => {
    const { user } = await open(STUB_BUSY_POST_ID)
    await loaded()
    await waitFor(() => expect(comments()).toHaveLength(50))

    await user.click(screen.getByRole('button', { name: 'Load more comments' }))

    await waitFor(() => expect(comments()).toHaveLength(55))
    expect(document.activeElement).toBe(comments()[50])
    expect(screen.queryByRole('button', { name: 'Load more comments' })).not.toBeInTheDocument()
  })

  it('asks a non-member to join, shows nothing of the post, then shows it once joined', async () => {
    const { user } = await open(POST, { member: false })

    expect(await screen.findByRole('heading', { name: 'Join this community to view this post' })).toBeInTheDocument()
    expect(screen.getByText(/This post is in Sleep/)).toBeInTheDocument()
    expect(document.body.textContent).not.toMatch(/White noise|Jordan/)

    await user.click(screen.getByRole('button', { name: 'Join Sleep' }))

    expect(await screen.findByRole('heading', { level: 1, name: "Jordan's post in Sleep" })).toBeInTheDocument()
  })

  it("says when a post isn't available", async () => {
    await open('no-such-post')
    expect(await screen.findByRole('heading', { name: "This post isn't available" })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to Sleep' })).toBeInTheDocument()
  })

  it('offers Try again when the post does not load', async () => {
    vi.spyOn(postApi, 'getPost').mockRejectedValueOnce(new TypeError('offline'))
    const { user } = await open()
    expect(await screen.findByText(/We couldn't load this post/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Try again' }))
    await loaded()
  })

  it('moves to the right address when the link names another community', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    const { router } = renderApp(path(POST, '7e57c0de-0000-4000-8000-000000000003'))
    await waitFor(() => expect(router.state.location.pathname).toBe(path()))
  })

  it('likes the post at once and keeps it', async () => {
    const { user } = await open()
    await loaded()
    const like = within(postArticle()).getByRole('button', { name: "Like Jordan's post" })
    expect(like).toHaveAttribute('aria-pressed', 'false')

    await user.click(like)

    expect(like).toHaveAttribute('aria-pressed', 'true')
    expect(postArticle()).toHaveTextContent('7 likes')
    await waitFor(async () => expect((await stubPostApi.getPost(POST)).isLiked).toBe(true))
    await user.click(like)
    await waitFor(async () => expect((await stubPostApi.getPost(POST)).likeCount).toBe(6))
    expect(like).toHaveAttribute('aria-pressed', 'false')
  })

  it('shows a like straight away and puts it back with a message when it fails', async () => {
    let fail!: (e: unknown) => void
    vi.spyOn(postApi, 'likePost').mockReturnValue(new Promise<PostLike>((_, reject) => { fail = reject }))
    const { user } = await open()
    await loaded()
    const like = within(postArticle()).getByRole('button', { name: "Like Jordan's post" })

    await user.click(like)
    expect(like).toHaveAttribute('aria-pressed', 'true')
    expect(postArticle()).toHaveTextContent('7 likes')

    fail(new ApiError(429, 'RateLimited', undefined, {}, { retryAfterSeconds: 60 }))

    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't like this post.")
    expect(like).toHaveAttribute('aria-pressed', 'false')
    expect(postArticle()).toHaveTextContent('6 likes')
  })

  it('likes a comment, and rolls a failed one back', async () => {
    const { user } = await open()
    await loaded()
    await waitFor(() => expect(comments()).toHaveLength(4))
    const first = comments()[0]
    const like = within(first).getByRole('button', { name: /^Like .*'s comment$/ })

    await user.click(like)
    expect(like).toHaveAttribute('aria-pressed', 'true')
    await waitFor(async () => expect((await stubPostApi.comments(POST)).items[0].isLiked).toBe(true))

    vi.spyOn(postApi, 'unlikeComment').mockRejectedValueOnce(new TypeError('offline'))
    await user.click(like)
    expect(await screen.findByRole('alert')).toHaveTextContent("We couldn't unlike that comment.")
    expect(like).toHaveAttribute('aria-pressed', 'true')
  })

  it('adds a comment at the end and counts it, then deletes it', async () => {
    const { user } = await open()
    await loaded()
    await waitFor(() => expect(comments()).toHaveLength(4))

    await user.type(screen.getByLabelText('Write a comment'), 'We tried this too!')
    await user.click(screen.getByRole('button', { name: 'Comment' }))

    expect(await screen.findByText('Your comment was added.')).toBeInTheDocument()
    expect(comments()).toHaveLength(5)
    expect(comments()[4]).toHaveTextContent('Dana')
    expect(comments()[4]).toHaveTextContent('We tried this too!')
    expect(postArticle()).toHaveTextContent('5 comments')
    expect(screen.getByLabelText('Write a comment')).toHaveValue('')

    await user.click(within(comments()[4]).getByRole('button', { name: "More actions for Dana's comment" }))
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Edit comment', 'Delete comment'])
    await user.click(screen.getByRole('menuitem', { name: 'Delete comment' }))
    await user.click(within(screen.getByRole('alertdialog', { name: 'Delete this comment?' })).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByText('Your comment was deleted.')).toBeInTheDocument()
    expect(comments()).toHaveLength(4)
    expect(postArticle()).toHaveTextContent('4 comments')
  })

  it('asks for the house rules before the first comment', async () => {
    const { user } = await open(POST, { agreed: false })
    await loaded()
    await user.type(screen.getByLabelText('Write a comment'), 'Hello')
    await user.click(screen.getByRole('button', { name: 'Comment' }))

    const rules = await screen.findByRole('alertdialog', { name: 'House rules' })
    expect(rules).toHaveTextContent('Before you comment')
    await user.click(within(rules).getByRole('button', { name: 'I agree' }))
    expect(await screen.findByText('Your comment was added.')).toBeInTheDocument()
  })

  it('edits my comment in place', async () => {
    const mine = await (async () => {
      await signInDemo()
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
      return stubPostApi.addComment(POST, { body: 'first go' })
    })()
    const { user } = renderApp(path())
    await loaded()
    await waitFor(() => expect(comments()).toHaveLength(5))

    await user.click(within(comments()[4]).getByRole('button', { name: /More actions/ }))
    await user.click(screen.getByRole('menuitem', { name: 'Edit comment' }))
    const box = screen.getByLabelText('Edit your comment')
    await user.clear(box)
    await user.type(box, 'second go')
    await user.click(screen.getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('Your comment was updated.')).toBeInTheDocument()
    expect(comments()[4]).toHaveTextContent('second go')
    expect(comments()[4]).toHaveTextContent('Edited')
    expect((await stubPostApi.comments(POST)).items.find((c) => c.id === mine.id)!.body).toBe('second go')
  })

  it("reports someone else's comment, and blocking them hides their comments", async () => {
    const { user } = await open()
    await loaded()
    await waitFor(() => expect(comments()).toHaveLength(4))
    const first = comments()[0]
    const name = within(first).getByRole('heading', { level: 3 }).textContent!

    await user.click(within(first).getByRole('button', { name: `More actions for ${name}'s comment` }))
    expect(screen.getAllByRole('menuitem').map((m) => m.textContent)).toEqual(['Report comment', `Block ${name}`])
    await user.click(screen.getByRole('menuitem', { name: 'Report comment' }))
    const dialog = screen.getByRole('alertdialog', { name: 'Report this comment?' })
    await user.click(within(dialog).getByRole('radio', { name: 'Bullying or harassment' }))
    await user.click(within(dialog).getByRole('button', { name: 'Send report' }))
    expect(await screen.findByText('Thank you for telling us. A moderator will look at this comment.')).toBeInTheDocument()
    expect(stubReports()).toEqual([expect.objectContaining({ target: 'comment', id: 'stub-comment-02-00', reason: 'harassment' })])

    await user.click(within(comments()[0]).getByRole('button', { name: /More actions/ }))
    await user.click(screen.getByRole('menuitem', { name: `Block ${name}` }))
    await user.click(within(screen.getByRole('alertdialog', { name: `Block ${name}?` })).getByRole('button', { name: 'Block' }))

    expect(await screen.findByText(`You blocked ${name}.`)).toBeInTheDocument()
    await loaded()
    await waitFor(() => expect(comments().length).toBeGreaterThan(0))
    expect(comments().map((c) => within(c).getByRole('heading', { level: 3 }).textContent)).not.toContain(name)
  })

  it('copies the link with Share and says so', async () => {
    const { user } = await open()
    await loaded()

    await user.click(screen.getByRole('button', { name: 'Share' }))

    expect(await screen.findByText('Link copied')).toBeInTheDocument()
    expect(await navigator.clipboard.readText()).toBe(`${window.location.origin}${path()}`)
  })

  it('shows the link to copy by hand when copying fails', async () => {
    const { user } = await open()
    await loaded()
    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new Error('denied'))

    await user.click(screen.getByRole('button', { name: 'Share' }))

    expect(await screen.findByLabelText(/We couldn't copy the link/)).toHaveValue(`${window.location.origin}${path()}`)
  })

  it('takes no comments on a locked post', async () => {
    await open(STUB_LOCKED_POST_ID)
    await loaded()
    expect(screen.getByText("This post is locked, so it can't take new comments.")).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a comment')).not.toBeInTheDocument()
  })

  it('shows the verify-email banner instead of the comment box', async () => {
    await signInDemo()
    const db = JSON.parse(localStorage.getItem('village.stub-db')!)
    db.users[db.sessionEmail].me.emailVerified = false
    localStorage.setItem('village.stub-db', JSON.stringify(db))
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    renderApp(path())
    await loaded()

    expect(screen.getByText('Verify your email address to post.')).toBeInTheDocument()
    expect(screen.queryByLabelText('Write a comment')).not.toBeInTheDocument()
  })

  it('deletes my own post after asking', async () => {
    const post = await (async () => {
      await signInDemo()
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
      return stubPostApi.createPost(STUB_SLEEP_ID, { body: 'Mine to delete' })
    })()
    const { user } = renderApp(path(post.id))
    await loaded()

    await user.click(within(postArticle()).getByRole('button', { name: "More actions for Dana's post" }))
    await user.click(screen.getByRole('menuitem', { name: 'Delete post' }))
    await user.click(within(screen.getByRole('alertdialog', { name: 'Delete this post?' })).getByRole('button', { name: 'Delete' }))

    expect(await screen.findByRole('heading', { name: 'Your post was deleted' })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Back to Sleep' })).toBeInTheDocument()
    expect((await stubPostApi.postFeed(STUB_SLEEP_ID)).items.map((p) => p.id)).not.toContain(post.id)
  })
})
