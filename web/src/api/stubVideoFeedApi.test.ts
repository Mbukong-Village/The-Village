import { beforeEach, describe, expect, it } from 'vitest'
import { stubCommunityApi } from '@village/client/api/stubCommunityApi'
import { stubSettingsApi } from '@village/client/api/stubSettingsApi'
import { STUB_FEED_PAGE, stubResetVideoFeedControls, stubSetOtherLikes, stubVideoFeedApi as api, stubVideoFeedControls, stubVideoReports } from '@village/client/api/stubVideoFeedApi'
import { ApiError } from '@village/client/api/types'
import { signInDemo } from '../test/family'

const SLEEP = '7e57c0de-0000-4000-8000-000000000001'
const FEEDING = '7e57c0de-0000-4000-8000-000000000002'

beforeEach(async () => {
  stubResetVideoFeedControls()
  await signInDemo()
})

const code = (p: Promise<unknown>) => p.then(() => 'ok', (e: unknown) => (e instanceof ApiError ? e.title : String(e)))

async function allIds() {
  const ids: string[] = []
  let cursor: string | null = null
  do {
    const page = await api.feed(cursor)
    ids.push(...page.items.map((v) => v.videoId))
    cursor = page.nextCursor
  } while (cursor)
  return ids
}

describe('the stub video feed', () => {
  it('says when nothing is joined, and is then caught up', async () => {
    const page = await api.feed()
    expect(page).toMatchObject({ items: [], nextCursor: null, allCaughtUp: true, joinedNothing: true })
  })

  it('pages the joined communities’ videos, newest first, and never an archived community’s', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    await stubCommunityApi.joinCommunity(FEEDING)
    const first = await api.feed()
    expect(first.items).toHaveLength(STUB_FEED_PAGE)
    expect(first).toMatchObject({ allCaughtUp: false, joinedNothing: false })
    const ids = await allIds()
    expect(ids).toHaveLength(16)
    expect(ids.every((id) => id.startsWith('stub-video-sleep') || id.startsWith('stub-video-feeding'))).toBe(true)
    expect(ids).not.toContain('stub-video-archived-1')
    // Nothing personal on a card.
    expect(Object.keys(first.items[0]).sort()).toEqual(
      ['commentCount', 'communityName', 'creatorDisplayName', 'creatorId', 'durationSeconds', 'hasCaptions', 'isLiked', 'likeCount', 'thumbnailUrl', 'title', 'videoId'])
  })

  it('hides "not interested" videos until undone, and a blocked creator’s for good', async () => {
    await stubCommunityApi.joinCommunity(FEEDING)
    await api.notInterested('stub-video-feeding-1')
    expect(await allIds()).not.toContain('stub-video-feeding-1')
    await api.undoNotInterested('stub-video-feeding-1')
    expect(await allIds()).toContain('stub-video-feeding-1')

    await api.blockCreator('stub-video-feeding-1')   // Priya
    expect(await allIds()).toEqual([])
    expect(await code(api.playback('stub-video-feeding-2'))).toBe('VideoNotFound')
  })

  it('gives playback only to members, with captions when the video has them', async () => {
    expect(await code(api.playback('stub-video-sleep-1'))).toBe('NotAMember')
    await stubCommunityApi.joinCommunity(SLEEP)
    const withCaptions = await api.playback('stub-video-sleep-1')
    expect(withCaptions.captions).toEqual([expect.objectContaining({ language: 'en', label: 'English' })])
    expect(Date.parse(withCaptions.expiresAt)).toBeGreaterThan(Date.now())
    expect((await api.playback('stub-video-sleep-2')).captions).toEqual([])
  })

  it('likes once per person, and can be told to fail', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    stubSetOtherLikes('stub-video-sleep-1', 4)
    expect(await api.like('stub-video-sleep-1')).toEqual({ videoId: 'stub-video-sleep-1', likeCount: 5, isLiked: true })
    expect((await api.like('stub-video-sleep-1')).likeCount).toBe(5)
    expect(await api.unlike('stub-video-sleep-1')).toEqual({ videoId: 'stub-video-sleep-1', likeCount: 4, isLiked: false })

    stubVideoFeedControls.failNextLike = true
    expect(await code(api.like('stub-video-sleep-1'))).toBe('ServiceUnavailable')
    expect((await api.like('stub-video-sleep-1')).isLiked).toBe(true)   // only the next one fails
  })

  it('makes playback fail on demand', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    stubVideoFeedControls.failPlayback = new Set(['stub-video-sleep-3'])
    expect(await code(api.playback('stub-video-sleep-3'))).toBe('ServiceUnavailable')
    expect(await code(api.playback('stub-video-sleep-4'))).toBe('ok')
  })

  it('screens comments like post comments and counts them', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    expect(await code(api.addComment('stub-video-sleep-1', { body: 'crypto giveaway here' }))).toBe('ContentBlocked')
    expect(await code(api.addComment('stub-video-sleep-1', { body: 'Call me on 07700 900123' }))).toBe('PersonalDetailsWarning')
    const ok = await api.addComment('stub-video-sleep-1', { body: 'This helped, thank you!' })
    expect(ok).toMatchObject({ isMine: true, isPending: false, videoId: 'stub-video-sleep-1' })
    expect((await api.comments('stub-video-sleep-1')).items.map((c) => c.body)).toEqual(['This helped, thank you!'])
    expect((await api.feed()).items.find((v) => v.videoId === 'stub-video-sleep-1')?.commentCount).toBe(1)
  })

  it('keeps one report per person and checks the reason', async () => {
    await stubCommunityApi.joinCommunity(SLEEP)
    expect(await code(api.report('stub-video-sleep-1', 'boring' as never))).toBe('ReasonInvalid')
    await api.report('stub-video-sleep-1', 'child_safety', 'Shows a child’s school')
    await api.report('stub-video-sleep-1', 'spam')
    expect(stubVideoReports()).toEqual([expect.objectContaining({ videoId: 'stub-video-sleep-1', reason: 'child_safety' })])
  })
})

describe('the stub settings', () => {
  it('has break reminders on until switched off, per account', async () => {
    expect(await stubSettingsApi.getSettings()).toEqual({ breakReminders: true })
    expect(await stubSettingsApi.updateSettings({ breakReminders: false })).toEqual({ breakReminders: false })
    expect(await stubSettingsApi.getSettings()).toEqual({ breakReminders: false })
  })
})
