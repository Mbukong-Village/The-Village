import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { STUB_HOUSE_RULES, STUB_SLEEP_ID, stubImageControls, stubModerationApi, stubPostApi } from '@village/client/api/stubPostApi'
import { CHILD_DECLARATION } from '@village/client/lib/imageRules'
import { signInDemo } from '../test/family'
import { renderApp } from '../test/renderApp'
import {
  photo, signInDemoAs, signInWriter, writerCommentsWithPicture, writerPosts, writerPostsPictures,
} from '../test/staff'

afterEach(() => {
  vi.restoreAllMocks()
  stubImageControls.reset()
})

const POTTY = '7e57c0de-0000-4000-8000-000000000003'
const feed = () => screen.getByRole('region', { name: 'Posts' })
const cards = () => within(feed()).queryAllByRole('article')
const fileInput = () => document.body.querySelector<HTMLInputElement>('input[type=file]')!

// Dana, a member of Potty Training (empty to start) who has agreed to the house rules, on its page.
async function openPotty({ agreed = true } = {}) {
  await signInDemo()
  await stubCommunityApi.joinCommunity(POTTY)
  if (agreed) await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
  const app = renderApp(`/communities/${POTTY}`)
  await screen.findByRole('heading', { name: 'No posts yet' })
  return app
}

describe('Photos in posts', () => {
  it('adds photos with previews, needs the declaration, and the post waits for review', async () => {
    const { user } = await openPotty()

    await user.upload(fileInput(), [photo('park.jpg'), photo('swing.png', 'image/png')])
    expect(await screen.findByRole('img', { name: 'Preview of park.jpg' })).toBeInTheDocument()
    expect(await screen.findByRole('img', { name: 'Preview of swing.png' })).toBeInTheDocument()
    expect(screen.getByText(/A moderator checks every picture/)).toBeInTheDocument()

    // No text is fine with photos, but the box must be ticked.
    await user.click(screen.getByRole('button', { name: 'Post' }))
    expect(await screen.findByText('Tick the box to confirm that any child shown is your own or that you have permission.')).toBeInTheDocument()
    expect(cards()).toHaveLength(0)

    await user.click(screen.getByRole('checkbox', { name: CHILD_DECLARATION }))
    await user.click(screen.getByRole('button', { name: 'Post' }))

    expect(await screen.findByText(/Your post is waiting for a moderator to check it/)).toBeInTheDocument()
    expect(cards()).toHaveLength(1)
    expect(cards()[0]).toHaveTextContent('Awaiting review')
    expect(cards()[0]).toHaveTextContent('Only you can see this until a moderator has checked it, pictures included.')
    expect(within(cards()[0]).getAllByRole('button', { name: /^Picture \d of 2 in Dana's post/ })).toHaveLength(2)
    // The box is empty again.
    expect(screen.queryByRole('img', { name: /^Preview of/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: CHILD_DECLARATION })).not.toBeInTheDocument()
  })

  it("shows files it can't use, and asks to remove them before posting", async () => {
    const { user } = await openPotty()

    // The picker offers only pictures, but a browser can still hand over another type.
    fireEvent.change(fileInput(), { target: { files: [photo('clip.gif', 'image/gif')] } })
    expect(await screen.findByText(/Choose a JPEG, PNG or WebP picture/)).toBeInTheDocument()
    await user.type(screen.getByLabelText('Write a post'), 'Hello')
    await user.click(screen.getByRole('button', { name: 'Post' }))
    expect(await screen.findByRole('alert')).toHaveTextContent("Remove the photos that couldn't be added, then try again.")

    await user.click(screen.getByRole('button', { name: 'Remove clip.gif' }))
    expect(screen.queryByText(/Choose a JPEG, PNG or WebP picture/)).not.toBeInTheDocument()
  })

  it('says when a picture could not be saved', async () => {
    const { user } = await openPotty()
    stubImageControls.failNextUpload('StoreUnavailable', 503)
    await user.upload(fileInput(), photo('big.jpg'))
    expect(await screen.findByText(/Pictures can't be saved right now/)).toBeInTheDocument()
  })

  it('shows the house rules when they still need agreeing to, then finishes the upload', async () => {
    const { user } = await openPotty({ agreed: false })

    await user.upload(fileInput(), photo('first.jpg'))
    const rules = await screen.findByRole('alertdialog', { name: 'House rules' })
    expect(rules).toHaveTextContent('tick the box that says so')
    await user.click(within(rules).getByRole('button', { name: 'I agree' }))

    expect(await screen.findByRole('img', { name: 'Preview of first.jpg' })).toBeInTheDocument()
    expect((await stubPostApi.houseRules()).acceptedByMe).toBe(true)
  })

  it('says the house rules are needed when the writer says "Not now"', async () => {
    const { user } = await openPotty({ agreed: false })

    await user.upload(fileInput(), photo('first.jpg'))
    await user.click(within(await screen.findByRole('alertdialog', { name: 'House rules' })).getByRole('button', { name: 'Not now' }))

    expect(await screen.findByText(/Agree to the house rules to add photos/)).toBeInTheDocument()
  })

  it('takes up to 4 photos', async () => {
    const { user } = await openPotty()

    await user.upload(fileInput(), ['a', 'b', 'c', 'd', 'e'].map((n) => photo(`${n}.jpg`)))

    await waitFor(() => expect(screen.getAllByRole('img', { name: /^Preview of/ })).toHaveLength(4))
    expect(screen.getByText(/You can add up to 4 photos. The rest weren't added./)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Add (more )?photos/ })).not.toBeInTheDocument()
  })

  it('opens a picture full size, moves between them, and closes with Escape', async () => {
    const { user } = await openPotty()
    await user.upload(fileInput(), [photo('a.jpg'), photo('b.jpg')])
    await screen.findByRole('img', { name: 'Preview of b.jpg' })
    await user.click(screen.getByRole('checkbox', { name: CHILD_DECLARATION }))
    await user.click(screen.getByRole('button', { name: 'Post' }))
    const first = await screen.findByRole('button', { name: "Picture 1 of 2 in Dana's post: open full size" })

    await user.click(first)
    const viewer = screen.getByRole('dialog', { name: "Picture 1 of 2 in Dana's post" })
    expect(within(viewer).getByRole('button', { name: 'Close' })).toHaveFocus()
    await user.click(within(viewer).getByRole('button', { name: 'Next' }))
    expect(screen.getByRole('dialog', { name: "Picture 2 of 2 in Dana's post" })).toBeInTheDocument()
    expect(screen.getByRole('img', { name: "Picture 2 of 2 in Dana's post" })).toHaveAttribute('src', expect.stringContaining('.jpg'))

    await user.keyboard('{Escape}')
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    expect(first).toHaveFocus()
  })
})

describe('A photo in a comment', () => {
  it('adds one photo, and the comment waits for review', async () => {
    await signInDemo()
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    await stubPostApi.acceptHouseRules(STUB_HOUSE_RULES.version)
    const { user } = renderApp(`/communities/${STUB_SLEEP_ID}/posts/stub-post-sleep-02`)
    await screen.findByRole('region', { name: 'Comments' })

    expect(screen.getByRole('button', { name: 'Add a photo' })).toBeInTheDocument()
    await user.upload(fileInput(), photo('ours.jpg'))
    await screen.findByRole('img', { name: 'Preview of ours.jpg' })
    expect(screen.queryByRole('button', { name: 'Add a photo' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('checkbox', { name: CHILD_DECLARATION }))
    await user.click(screen.getByRole('button', { name: 'Comment' }))

    expect(await screen.findByText(/Your comment is waiting for a moderator to check it/)).toBeInTheDocument()
    const mine = await screen.findByRole('article', { name: 'Dana' })
    expect(mine).toHaveTextContent('Awaiting review')
    expect(within(mine).getByRole('button', { name: "Picture in Dana's comment: open full size" })).toBeInTheDocument()
  })

  it('a rejected comment is shown only to its writer, with the reason', async () => {
    await writerPosts('A question about naps')
    const comment = await writerCommentsWithPicture('stub-post-sleep-02')
    await signInDemoAs('Moderator')
    const item = (await stubModerationApi.commentReviewQueue()).items.find((i) => i.id === comment.id)!
    await stubModerationApi.rejectComment(item.id, item.submittedAt, 'Shows a school badge')
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
    expect((await stubPostApi.comments('stub-post-sleep-02')).items.some((c) => c.id === comment.id)).toBe(false)

    await signInWriter()
    renderApp(`/communities/${STUB_SLEEP_ID}/posts/stub-post-sleep-02`)
    const mine = await screen.findByRole('article', { name: 'Wren' })
    expect(mine).toHaveTextContent('Not approved')
    expect(mine).toHaveTextContent('Reason: Shows a school badge')
  })
})

describe('Reviewing pictures (/moderation)', () => {
  it('shows a post\'s pictures and a comment with its picture, and approves the comment', async () => {
    await writerPostsPictures(2)
    await writerCommentsWithPicture('stub-post-sleep-02')
    await signInDemoAs('Moderator')
    const { user } = renderApp('/moderation')

    const posts = await screen.findByRole('list', { name: 'Posts waiting for review' })
    const withPictures = within(posts).getAllByRole('article', { name: "Wren's post" }).find((a) => a.textContent?.includes('2 pictures'))!
    expect(within(withPictures).getAllByRole('button', { name: /^Picture \d of 2 in Wren's post/ })).toHaveLength(2)

    const comments = await screen.findByRole('list', { name: 'Comments waiting for review' })
    const item = within(comments).getByRole('article', { name: "Wren's comment" })
    expect(item).toHaveTextContent('1 picture')
    expect(item).toHaveTextContent('On the post:')
    expect(item).toHaveTextContent('Ours at the park')
    await user.click(within(item).getByRole('button', { name: "Approve Wren's comment" }))

    expect(await screen.findByRole('status')).toHaveTextContent("Approved. Wren's comment is now published in Sleep.")
    expect(screen.getByText('No comments are waiting for review.')).toBeInTheDocument()
    await signInWriter()
    const thread = await stubPostApi.comments('stub-post-sleep-02')
    expect(thread.items.find((c) => c.body === 'Ours at the park')?.isPending).toBe(false)
  })
})
