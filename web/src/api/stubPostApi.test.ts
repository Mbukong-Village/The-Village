import { beforeEach, describe, expect, it } from 'vitest'
import { stubAuthApi, stubSetRoles, stubSignedInUser } from '@village/client/api/stubAuthApi'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import {
  STUB_BUSY_POST_ID, STUB_HOUSE_RULES, STUB_LOCKED_POST_ID, STUB_SLEEP_ID, stubModerationApi, stubPostApi as api, stubReports,
} from '@village/client/api/stubPostApi'
import { ApiError } from '@village/client/api/types'

// The stub must follow the same rules as the real API (api/Api/Posting, PostEndpoints), or page tests
// would pass against wrong behaviour.
describe('stubPostApi', () => {
  const POTTY = '7e57c0de-0000-4000-8000-000000000003'
  const err = (p: Promise<unknown>) => p.then(() => { throw new Error('expected a refusal') }, (e: unknown) => e as ApiError)

  // Edits the stub's stored user, e.g. to unverify or suspend them.
  function editMe(change: (me: Record<string, unknown>) => void) {
    const db = JSON.parse(localStorage.getItem('village.stub-db')!)
    change(db.users[db.sessionEmail].me)
    localStorage.setItem('village.stub-db', JSON.stringify(db))
  }

  // Signs in as a new Parent with this display name.
  async function signInAs(displayName: string) {
    const email = `${displayName.toLowerCase()}-${crypto.randomUUID()}@village.test`
    await stubAuthApi.register({ email, password: 'Str0ng!pass', dateOfBirth: '1980-01-01', role: 'Parent' })
    await stubAuthApi.login(email, 'Str0ng!pass')
    editMe((me) => { me.profile = { ...(me.profile as object), displayName }; me.profileComplete = true })
  }

  // The signed-in user joins and accepts the house rules: ready to post.
  async function ready(community = POTTY) {
    await stubCommunityApi.joinCommunity(community)
    await api.acceptHouseRules(STUB_HOUSE_RULES.version)
  }

  beforeEach(async () => {
    await stubAuthApi.login('demo@village.test', 'Demo!pass1')
  })

  it('pages the seeded Sleep feed newest first, 20 at a time', async () => {
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)

    const first = await api.postFeed(STUB_SLEEP_ID)
    const second = await api.postFeed(STUB_SLEEP_ID, first.nextCursor)

    expect(first.items).toHaveLength(20)
    expect(second.items).toHaveLength(3)
    expect(second.nextCursor).toBeNull()
    const times = [...first.items, ...second.items].map((p) => p.createdAt)
    expect(times).toEqual([...times].sort().reverse())
    expect(first.items[0].author.displayName).toBe('Sam')
  })

  it('refuses non-members with NotAMember and the community id, and nothing about the post', async () => {
    const e1 = await err(api.postFeed(STUB_SLEEP_ID))
    const e2 = await err(api.getPost('stub-post-sleep-00'))
    const e3 = await err(api.createPost(STUB_SLEEP_ID, { body: 'hi' }))

    for (const e of [e1, e2, e3]) {
      expect([e.status, e.title]).toEqual([403, 'NotAMember'])
      expect(e.extras).toEqual({ communityId: STUB_SLEEP_ID })
    }
    expect(JSON.stringify(e2)).not.toContain('nap')
  })

  it('is 404 for unknown communities and posts', async () => {
    expect((await err(api.postFeed('no-such-community'))).title).toBe('CommunityNotFound')
    expect((await err(api.getPost('no-such-post'))).title).toBe('PostNotFound')
  })

  it('needs the current house rules before posting, but not before reading', async () => {
    await stubCommunityApi.joinCommunity(POTTY)

    expect((await api.postFeed(POTTY)).items).toEqual([])
    expect((await err(api.createPost(POTTY, { body: 'hi' }))).title).toBe('HouseRulesNotAccepted')
    expect((await api.houseRules()).acceptedByMe).toBe(false)
    expect((await err(api.acceptHouseRules(STUB_HOUSE_RULES.version - 1))).title).toBe('HouseRulesOutdated')
    expect((await err(api.acceptHouseRules(STUB_HOUSE_RULES.version + 1))).title).toBe('HouseRulesOutdated')
    expect((await api.acceptHouseRules(STUB_HOUSE_RULES.version)).acceptedByMe).toBe(true)
    expect((await api.createPost(POTTY, { body: 'hi' })).isMine).toBe(true)
  })

  it('refuses unverified and suspended accounts', async () => {
    await ready()
    editMe((me) => { me.emailVerified = false })
    expect((await err(api.createPost(POTTY, { body: 'hi' }))).title).toBe('EmailUnverified')
    editMe((me) => { me.emailVerified = true; me.status = 'suspended' })
    expect((await err(api.createPost(POTTY, { body: 'hi' }))).title).toBe('AccountSuspended')
  })

  it('saves plain text, 1 to 2000 characters', async () => {
    await ready()

    expect((await api.createPost(POTTY, { body: '  <b>Bold</b> ideas  ' })).body).toBe('Bold ideas')
    expect((await err(api.createPost(POTTY, { body: '   ' }))).title).toBe('BodyEmpty')
    expect((await err(api.createPost(POTTY, { body: 'a'.repeat(2001) }))).title).toBe('BodyTooLong')
    expect((await api.createPost(POTTY, { body: 'a'.repeat(2000) })).body).toHaveLength(2000)
  })

  it('refuses blocked words, asks to confirm personal details, and holds flagged posts for review', async () => {
    await ready()

    expect((await err(api.createPost(POTTY, { body: 'buy followers', confirmed: true }))).status).toBe(422)
    const warning = await err(api.createPost(POTTY, { body: 'Crib at 12 Oak Street, call 555-123-4567' }))
    expect([warning.status, warning.title]).toEqual([422, 'PersonalDetailsWarning'])
    expect(warning.extras.personalDetails).toEqual(['PhoneNumber', 'StreetAddress'])
    expect((await api.postFeed(POTTY)).items).toEqual([])
    expect((await api.createPost(POTTY, { body: 'Crib at 12 Oak Street', confirmed: true })).isPending).toBe(false)

    const pending = await api.createPost(POTTY, { body: 'Some nights I want to hurt myself.' })
    expect(pending.isPending).toBe(true)
    expect((await api.postFeed(POTTY)).items.map((p) => p.id)).toContain(pending.id)

    await signInAs('Bea')
    await ready()
    expect((await api.postFeed(POTTY)).items.map((p) => p.id)).not.toContain(pending.id)
    expect((await err(api.getPost(pending.id))).title).toBe('PostNotFound')
  })

  it('lets only the author edit or delete, and deleted posts are 404', async () => {
    await ready()
    const post = await api.createPost(POTTY, { body: 'Original' })
    expect(post.editedAt).toBeNull()

    const edited = await api.editPost(post.id, { body: 'Edited' })
    expect([edited.body, edited.editedAt !== null]).toEqual(['Edited', true])

    await signInAs('Bea')
    await ready()
    expect((await err(api.editPost(post.id, { body: 'mine now' }))).title).toBe('NotAuthor')
    expect((await err(api.deletePost(post.id))).title).toBe('NotAuthor')

    await stubAuthApi.login('demo@village.test', 'Demo!pass1')
    await api.deletePost(post.id)
    expect((await err(api.getPost(post.id))).title).toBe('PostNotFound')
    expect((await err(api.deletePost(post.id))).title).toBe('PostNotFound')
  })

  it("keeps a post in review when it's edited", async () => {
    await ready()
    const pending = await api.createPost(POTTY, { body: 'Some nights I want to hurt myself.' })

    expect((await api.editPost(pending.id, { body: 'All better now' })).isPending).toBe(true)
  })

  it('blocking hides posts in both directions, and you cannot block yourself', async () => {
    await ready()
    const mine = await api.createPost(POTTY, { body: 'from Dana' })
    expect((await err(api.blockAuthor(mine.id))).title).toBe('CannotBlockSelf')

    await signInAs('Bea')
    await ready()
    const hers = await api.createPost(POTTY, { body: 'from Bea' })
    await api.blockAuthor(mine.id)
    expect((await api.postFeed(POTTY)).items.map((p) => p.id)).toEqual([hers.id])

    await stubAuthApi.login('demo@village.test', 'Demo!pass1')
    expect((await api.postFeed(POTTY)).items.map((p) => p.id)).toEqual([mine.id])
    expect((await err(api.getPost(hers.id))).title).toBe('PostNotFound')
  })

  it('records a report once', async () => {
    await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)

    await api.reportPost('stub-post-sleep-01', 'spam', ' looks like an ad ')
    await api.reportPost('stub-post-sleep-01', 'spam')

    expect(stubReports()).toEqual([
      { target: 'post', id: 'stub-post-sleep-01', reporterId: expect.any(String), reason: 'spam', note: 'looks like an ad' }])
  })

  it('allows 5 posts an hour', async () => {
    await ready()
    for (let i = 0; i < 5; i++) await api.createPost(POTTY, { body: `post ${i}` })

    const limited = await err(api.createPost(POTTY, { body: 'one more' }))

    expect([limited.status, limited.title]).toEqual([429, 'RateLimited'])
    expect(limited.extras.retryAfterSeconds).toBeGreaterThan(0)
  })

  it('shows the author by display name and marks my own posts', async () => {
    await ready()
    const post = await api.createPost(POTTY, { body: 'hello' })

    expect(post.author).toEqual({ displayName: 'Dana' })
    expect(post.isMine).toBe(true)
    await signInAs('Bea')
    await ready()
    expect((await api.getPost(post.id)).isMine).toBe(false)
  })

  describe('comments', () => {
    const commentIds = async (postId: string) => (await api.comments(postId)).items.map((c) => c.id)
    const commentCount = async (postId: string) => (await api.getPost(postId)).commentCount

    it('lists comments oldest first, 50 at a time, for members only', async () => {
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      const first = await api.comments(STUB_BUSY_POST_ID)
      expect(first.items).toHaveLength(50)
      expect(first.items[0]).toMatchObject({ body: 'Same here! (1)', author: { displayName: 'Priya' }, isMine: false, isLiked: false })
      const rest = await api.comments(STUB_BUSY_POST_ID, first.nextCursor)
      expect(rest.items.map((c) => c.body).at(-1)).toBe('Thanks for sharing. (55)')
      expect(rest.nextCursor).toBeNull()
      expect((await api.getPost(STUB_BUSY_POST_ID)).commentCount).toBe(55)

      await stubCommunityApi.leaveCommunity(STUB_SLEEP_ID)
      const refused = await err(api.comments(STUB_BUSY_POST_ID))
      expect([refused.status, refused.title, refused.extras]).toEqual([403, 'NotAMember', { communityId: STUB_SLEEP_ID }])
      expect((await err(api.comments('no-such-post'))).title).toBe('PostNotFound')
    })

    it('adds a plain-text comment of 1 to 1000 characters and counts it', async () => {
      await stubCommunityApi.joinCommunity(POTTY)
      const post = await (async () => { await api.acceptHouseRules(STUB_HOUSE_RULES.version); return api.createPost(POTTY, { body: 'Question' }) })()

      const comment = await api.addComment(post.id, { body: '  <i>Good</i> luck!  ' })

      expect(comment).toMatchObject({ postId: post.id, body: 'Good luck!', isMine: true, isPending: false, likeCount: 0,
        author: { displayName: 'Dana' }, editedAt: null })
      expect(await commentIds(post.id)).toEqual([comment.id])
      expect(await commentCount(post.id)).toBe(1)
      expect((await err(api.addComment(post.id, { body: ' ' }))).title).toBe('BodyEmpty')
      expect((await err(api.addComment(post.id, { body: 'a'.repeat(1001) }))).title).toBe('BodyTooLong')
      expect((await api.addComment(post.id, { body: 'a'.repeat(1000) })).body).toHaveLength(1000)
    })

    it('needs the house rules to comment, but not to read', async () => {
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      expect(await commentIds('stub-post-sleep-01')).toHaveLength(2)
      expect((await err(api.addComment('stub-post-sleep-01', { body: 'hi' }))).title).toBe('HouseRulesNotAccepted')
    })

    it('refuses comments on locked posts and on posts awaiting review', async () => {
      await ready(STUB_SLEEP_ID)
      const locked = await err(api.addComment(STUB_LOCKED_POST_ID, { body: 'hi' }))
      expect([locked.status, locked.title]).toEqual([409, 'PostLocked'])
      expect((await api.getPost(STUB_LOCKED_POST_ID)).isLocked).toBe(true)

      const pending = await api.createPost(STUB_SLEEP_ID, { body: 'I want to end it all' })
      const refused = await err(api.addComment(pending.id, { body: 'hi' }))
      expect([refused.status, refused.title]).toEqual([409, 'PostAwaitingReview'])
    })

    it('screens comments like posts; a flagged one is only for its author and not counted', async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      expect((await err(api.addComment(post.id, { body: 'crypto giveaway' }))).title).toBe('ContentBlocked')
      const warning = await err(api.addComment(post.id, { body: 'Text me on 07700 900123' }))
      expect([warning.status, warning.title, warning.extras.personalDetails]).toEqual([422, 'PersonalDetailsWarning', ['PhoneNumber']])
      await api.addComment(post.id, { body: 'Text me on 07700 900123', confirmed: true })

      const flagged = await api.addComment(post.id, { body: 'I could hurt myself' })
      expect(flagged.isPending).toBe(true)
      expect(await commentIds(post.id)).toContain(flagged.id)
      expect(await commentCount(post.id)).toBe(1)

      await signInAs('Bea')
      await ready()
      expect(await commentIds(post.id)).not.toContain(flagged.id)
      expect(await commentIds(post.id)).toHaveLength(1)
    })

    it('lets only the author edit or delete a comment, keeps the count right, and deleted is 404', async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      const mine = await api.addComment(post.id, { body: 'first' })

      const edited = await api.editComment(mine.id, { body: 'second' })
      expect(edited.body).toBe('second')
      expect(edited.editedAt).not.toBeNull()

      await signInAs('Bea')
      await ready()
      expect((await err(api.editComment(mine.id, { body: 'hers' }))).title).toBe('NotAuthor')
      expect((await err(api.deleteComment(mine.id))).title).toBe('NotAuthor')

      await stubAuthApi.login('demo@village.test', 'Demo!pass1')
      await api.deleteComment(mine.id)
      expect(await commentCount(post.id)).toBe(0)
      expect(await commentIds(post.id)).toEqual([])
      expect((await err(api.deleteComment(mine.id))).title).toBe('CommentNotFound')
      expect((await err(api.editComment(mine.id, { body: 'again' }))).title).toBe('CommentNotFound')
    })

    it("takes a comment flagged on edit out of the count, and an edit can't take it out of review", async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      const comment = await api.addComment(post.id, { body: 'fine' })

      expect((await api.editComment(comment.id, { body: 'I want to end it all' })).isPending).toBe(true)
      expect(await commentCount(post.id)).toBe(0)
      expect((await api.editComment(comment.id, { body: 'fine again' })).isPending).toBe(true)
      expect(await commentCount(post.id)).toBe(0)
    })

    it('blocking from a comment hides comments both ways, but counts still include them', async () => {
      await signInAs('Cal')
      await ready()
      const post = await api.createPost(POTTY, { body: "Cal's question" })

      await stubAuthApi.login('demo@village.test', 'Demo!pass1')
      await ready()
      const mine = await api.addComment(post.id, { body: 'from Dana' })
      expect((await err(api.blockCommentAuthor(mine.id))).title).toBe('CannotBlockSelf')

      await signInAs('Bea')
      await ready()
      const hers = await api.addComment(post.id, { body: 'from Bea' })
      await api.blockCommentAuthor(mine.id)
      expect(await commentIds(post.id)).toEqual([hers.id])

      await stubAuthApi.login('demo@village.test', 'Demo!pass1')
      expect(await commentIds(post.id)).toEqual([mine.id])
      expect(await commentCount(post.id)).toBe(2)
      expect((await err(api.likeComment(hers.id))).title).toBe('CommentNotFound')
    })

    it("hides a blocked person's post and its comments", async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      await signInAs('Bea')
      await ready()
      const hers = await api.addComment(post.id, { body: 'reply' })
      await api.blockAuthor(post.id)

      expect((await err(api.comments(post.id))).title).toBe('PostNotFound')
      expect((await err(api.editComment(hers.id, { body: 'x' }))).title).toBe('CommentNotFound')
    })

    it('records a comment report once', async () => {
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      const [comment] = (await api.comments('stub-post-sleep-01')).items
      await api.reportComment(comment.id, 'harassment', 'unkind')
      await api.reportComment(comment.id, 'harassment')

      expect(stubReports()).toEqual([{ target: 'comment', id: comment.id, reporterId: expect.any(String), reason: 'harassment', note: 'unkind' }])
    })

    it('allows 30 comments an hour', async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      for (let i = 0; i < 30; i++) await api.addComment(post.id, { body: `comment ${i}` })

      const limited = await err(api.addComment(post.id, { body: 'one more' }))
      expect([limited.status, limited.title]).toEqual([429, 'RateLimited'])
      expect(limited.extras.retryAfterSeconds).toBeGreaterThan(0)
    })
  })

  describe('likes', () => {
    it('likes and unlikes a post once each, however often it is asked', async () => {
      await ready(STUB_SLEEP_ID)
      const before = (await api.getPost('stub-post-sleep-01')).likeCount

      expect(await api.likePost('stub-post-sleep-01')).toEqual({ postId: 'stub-post-sleep-01', likeCount: before + 1, isLiked: true })
      expect((await api.likePost('stub-post-sleep-01')).likeCount).toBe(before + 1)
      expect(await api.getPost('stub-post-sleep-01')).toMatchObject({ likeCount: before + 1, isLiked: true })
      expect((await api.postFeed(STUB_SLEEP_ID)).items[1].isLiked).toBe(true)

      expect(await api.unlikePost('stub-post-sleep-01')).toEqual({ postId: 'stub-post-sleep-01', likeCount: before, isLiked: false })
      expect((await api.unlikePost('stub-post-sleep-01')).likeCount).toBe(before)
    })

    it('counts each person once, and isLiked is per person', async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Question' })
      await api.likePost(post.id)
      await signInAs('Bea')
      await ready()
      expect((await api.getPost(post.id)).isLiked).toBe(false)
      expect((await api.likePost(post.id)).likeCount).toBe(2)
    })

    it('needs the house rules, and content awaiting review cannot be liked', async () => {
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      expect((await err(api.likePost('stub-post-sleep-01'))).title).toBe('HouseRulesNotAccepted')

      await api.acceptHouseRules(STUB_HOUSE_RULES.version)
      const pending = await api.createPost(STUB_SLEEP_ID, { body: 'I want to end it all' })
      const refused = await err(api.likePost(pending.id))
      expect([refused.status, refused.title]).toEqual([409, 'PostAwaitingReview'])

      const flagged = await api.addComment('stub-post-sleep-01', { body: 'I could hurt myself' })
      expect((await err(api.likeComment(flagged.id))).title).toBe('CommentAwaitingReview')
    })

    it('still allows likes on a locked post', async () => {
      await ready(STUB_SLEEP_ID)
      expect((await api.likePost(STUB_LOCKED_POST_ID)).isLiked).toBe(true)
    })

    it('likes and unlikes a comment once each, and shows it in the list', async () => {
      await ready(STUB_SLEEP_ID)
      const [comment] = (await api.comments('stub-post-sleep-01')).items

      const liked = await api.likeComment(comment.id)
      expect(liked).toEqual({ commentId: comment.id, likeCount: comment.likeCount + 1, isLiked: true })
      expect((await api.likeComment(comment.id)).likeCount).toBe(comment.likeCount + 1)
      expect((await api.comments('stub-post-sleep-01')).items[0]).toMatchObject({ isLiked: true, likeCount: comment.likeCount + 1 })

      expect((await api.unlikeComment(comment.id)).likeCount).toBe(comment.likeCount)
      expect((await api.unlikeComment(comment.id)).likeCount).toBe(comment.likeCount)
    })
  })

  describe('pictures', () => {
    const file = (type = 'image/jpeg', size = 100) => new File([new Uint8Array(size)], 'p.jpg', { type })
    const upload = async () => (await api.uploadImage(file())).id

    it('checks the file, and needs the house rules', async () => {
      await stubCommunityApi.joinCommunity(POTTY)
      expect((await err(api.uploadImage(file()))).title).toBe('HouseRulesNotAccepted')
      await api.acceptHouseRules(STUB_HOUSE_RULES.version)
      expect((await err(api.uploadImage(file('image/gif')))).status).toBe(415)
      expect((await err(api.uploadImage(file('image/png', 0)))).title).toBe('ImageEmpty')
      expect((await err(api.uploadImage(file('image/webp', 10 * 1024 * 1024 + 1)))).title).toBe('ImageTooLarge')
      const image = await api.uploadImage(file('image/webp'))
      expect(image.thumbnailUrl).toContain(image.id)
    })

    it('takes only your own unused pictures, up to 4, with the declaration, and holds the post for review', async () => {
      await ready()
      const a = await upload()
      expect((await err(api.createPost(POTTY, { body: 'Hi', imageIds: [a] }))).title).toBe('ImagesNotDeclared')
      const five = [a, await upload(), await upload(), await upload(), await upload()]
      expect((await err(api.createPost(POTTY, { body: 'Hi', imageIds: five, childDeclaration: true }))).title).toBe('TooManyImages')
      expect((await err(api.createPost(POTTY, { body: 'Hi', imageIds: [a, a], childDeclaration: true }))).title).toBe('ImageNotAvailable')

      const post = await api.createPost(POTTY, { body: '', imageIds: [five[1], a], childDeclaration: true })
      expect(post.isPending).toBe(true)
      expect(post.images.map((i) => i.id)).toEqual([five[1], a])
      expect((await err(api.createPost(POTTY, { body: 'Again', imageIds: [a], childDeclaration: true }))).title).toBe('ImageNotAvailable')

      await signInAs('Bo')
      await ready()
      expect((await err(api.createPost(POTTY, { body: 'Mine?', imageIds: [five[2]], childDeclaration: true }))).title).toBe('ImageNotAvailable')
      expect((await api.postFeed(POTTY)).items).toEqual([]) // still waiting for review
    })

    it('holds a comment with a picture until approved, then counts it', async () => {
      await ready(STUB_SLEEP_ID)
      const before = (await api.getPost(STUB_BUSY_POST_ID)).commentCount
      const comment = await api.addComment(STUB_BUSY_POST_ID, { body: '', imageIds: [await upload()], childDeclaration: true })
      expect(comment.isPending).toBe(true)
      expect((await err(api.addComment(STUB_BUSY_POST_ID, { body: 'x', imageIds: [await upload(), await upload()], childDeclaration: true }))).title)
        .toBe('TooManyImages')

      await signInAs('Mo')
      stubSetRoles(stubSignedInUser()!.email, ['Parent', 'Moderator'])
      const item = (await stubModerationApi.commentReviewQueue()).items.find((i) => i.id === comment.id)!
      expect(item.images).toHaveLength(1)
      await stubModerationApi.approveComment(item.id, item.submittedAt)
      await stubCommunityApi.joinCommunity(STUB_SLEEP_ID)
      expect((await api.getPost(STUB_BUSY_POST_ID)).commentCount).toBe(before + 1)
    })

    it('stops showing the pictures of a deleted post', async () => {
      await ready()
      const post = await api.createPost(POTTY, { body: 'Bye', imageIds: [await upload()], childDeclaration: true })
      await api.deletePost(post.id)
      const db = JSON.parse(localStorage.getItem('village.stub-posts-v4')!)
      expect(db.images.every((i: { removed: boolean }) => i.removed)).toBe(true)
    })
  })
})
