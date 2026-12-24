import type { VideoFeedApi } from './videoFeedApi'
import { ApiError, type FeedVideo, type PostRequest, type VideoComment } from './types'
import { stubSignedInUser, stubDisplayNameOf } from './stubAuthApi'
import { stubCommunityAccess, stubCommunityApi } from './stubCommunityApi'
import { COMMENT_MAX, cleanText, screen, textProblem } from '../lib/postRules'
import { REPORT_REASONS, REPORT_NOTE_MAX } from '../lib/postText'
import { stubDelay, stubStorage } from './stubStorage'

/*
 * An in-browser stand-in for the swipe feed's API, mirroring its rules and error shapes:
 * - the feed holds published videos from communities the signed-in person has joined (archived ones
 *   never), newest first, 10 a page (the API's fair mix across communities isn't copied here); nothing
 *   they marked "not interested", nothing across a block (either way);
 * - likes, comments (screened like post comments), reports (once per person) and blocks, kept in
 *   localStorage per person.
 * Playback links point at stubVideoFeedConfig.hlsUrl (the web app's VITE_STUB_HLS_URL) when set (any test HLS stream, for trying the player in
 * development), otherwise at an address that never plays. Tests steer failures with stubVideoFeedControls.
 */

interface SeedVideo { id: string; communityId: string; creator: string; title: string; minutesAgo: number; seconds: number; captions: boolean }
interface StubDb {
  likes: string[] // "userId|videoId"
  extraLikes: Record<string, number> // likes from other people, by video
  comments: (VideoComment & { authorId: string })[]
  reports: { userId: string; videoId: string; reason: string; note: string | null }[]
  blocks: [string, string][] // [blocker, blocked]
  notInterested: string[] // "userId|videoId"
}

const KEY = 'village.stub-video-feed'
const DELAY_MS = stubDelay(300)
const wait = () => new Promise((r) => setTimeout(r, DELAY_MS))
export const STUB_FEED_PAGE = 10

const topic = (n: number) => `7e57c0de-0000-4000-8000-${String(n).padStart(12, '0')}`
export const STUB_ARCHIVED_COMMUNITY = 'stub-archived-topic'
const CREATORS = ['Sam', 'Priya', 'Tom', 'Ama']
export const stubCreatorId = (name: string) => `stub-creator-${name.toLowerCase()}`

// 24 videos across four Topic communities (and one archived): Sleep is the busiest.
const SEED: SeedVideo[] = [
  ...Array.from({ length: 10 }, (_, i) => ({ id: `stub-video-sleep-${i + 1}`, communityId: topic(1), creator: CREATORS[i % 2], title: `Sleep tip ${i + 1}`, minutesAgo: 10 + i * 30, seconds: 45 + i * 10, captions: i % 3 === 0 })),
  ...Array.from({ length: 6 }, (_, i) => ({ id: `stub-video-feeding-${i + 1}`, communityId: topic(2), creator: 'Priya', title: `First foods ${i + 1}`, minutesAgo: 25 + i * 60, seconds: 90, captions: false })),
  ...Array.from({ length: 4 }, (_, i) => ({ id: `stub-video-potty-${i + 1}`, communityId: topic(3), creator: 'Tom', title: `Potty training ${i + 1}`, minutesAgo: 40 + i * 90, seconds: 120, captions: true })),
  ...Array.from({ length: 3 }, (_, i) => ({ id: `stub-video-work-${i + 1}`, communityId: topic(4), creator: 'Ama', title: `Back to work ${i + 1}`, minutesAgo: 55 + i * 120, seconds: 200, captions: false })),
  { id: 'stub-video-archived-1', communityId: STUB_ARCHIVED_COMMUNITY, creator: 'Sam', title: 'From an archived community', minutesAgo: 5, seconds: 60, captions: false },
]
const COMMUNITY_NAMES: Record<string, string> = {
  [topic(1)]: 'Sleep', [topic(2)]: 'Feeding and Nutrition', [topic(3)]: 'Potty Training', [topic(4)]: 'Working Parents', [STUB_ARCHIVED_COMMUNITY]: 'Single Parents',
}

/** For tests: make things fail. */
// Set by the app: a real HLS stream for every stub video (the web app passes VITE_STUB_HLS_URL).
export const stubVideoFeedConfig: { hlsUrl?: string } = {}

export const stubVideoFeedControls: {
  failPlayback?: Set<string> // these video ids can't play (their playback link request fails)
  failNextLike?: boolean
  failNextFeed?: boolean
} = {}

export function stubResetVideoFeedControls() {
  delete stubVideoFeedControls.failPlayback
  delete stubVideoFeedControls.failNextLike
  delete stubVideoFeedControls.failNextFeed
}

const load = (): StubDb => JSON.parse(stubStorage().getItem(KEY) ?? 'null') as StubDb ?? { likes: [], extraLikes: {}, comments: [], reports: [], blocks: [], notInterested: [] }
const save = (db: StubDb) => stubStorage().setItem(KEY, JSON.stringify(db))
const problem = (status: number, code: string, detail: string, extras: Record<string, unknown> = {}) => new ApiError(status, code, detail, {}, extras)
const unavailable = () => problem(502, 'ServiceUnavailable', "We couldn't reach The Village. Try again.")

function me(): string {
  const user = stubSignedInUser()
  if (!user) throw new ApiError(401, 'unauthorized')
  if (!user.roles.includes('Parent')) throw new ApiError(403, 'forbidden')
  return user.id
}

const blockedBetween = (db: StubDb, a: string, b: string) => db.blocks.some(([x, y]) => (x === a && y === b) || (x === b && y === a))

// What the person may see, whether or not it's in their feed (playback, comments, likes, reports).
function visible(db: StubDb, userId: string, videoId: string): SeedVideo {
  const v = SEED.find((x) => x.id === videoId)
  const access = v ? stubCommunityAccess(v.communityId) : undefined
  if (!v || v.communityId === STUB_ARCHIVED_COMMUNITY || blockedBetween(db, userId, stubCreatorId(v.creator)))
    throw problem(404, 'VideoNotFound', "This video isn't available.")
  if (!access?.member) throw problem(403, 'NotAMember', 'Join this community to see its videos.')
  return v
}

function card(db: StubDb, userId: string, v: SeedVideo): FeedVideo {
  const liked = db.likes.includes(`${userId}|${v.id}`)
  return {
    videoId: v.id, title: v.title, creatorDisplayName: v.creator, creatorId: stubCreatorId(v.creator), communityName: COMMUNITY_NAMES[v.communityId],
    thumbnailUrl: null, durationSeconds: v.seconds,
    likeCount: (db.extraLikes[v.id] ?? 0) + db.likes.filter((l) => l.endsWith(`|${v.id}`)).length,
    commentCount: db.comments.filter((c) => c.videoId === v.id && (!c.isPending || c.authorId === userId)).length,
    isLiked: liked, hasCaptions: v.captions,
  }
}

function likeResult(db: StubDb, userId: string, v: SeedVideo) {
  const c = card(db, userId, v)
  return { videoId: v.id, likeCount: c.likeCount, isLiked: c.isLiked }
}

export const stubVideoFeedApi: VideoFeedApi = {
  async feed(cursor) {
    await wait()
    const userId = me()
    if (stubVideoFeedControls.failNextFeed) { stubVideoFeedControls.failNextFeed = false; throw unavailable() }
    const db = load()
    const joined = SEED.map((v) => v.communityId).filter((id, i, all) => all.indexOf(id) === i && stubCommunityAccess(id).member && id !== STUB_ARCHIVED_COMMUNITY)
    // Any community counts, Monthly groups included (they may have no videos yet).
    const anyJoined = (await stubCommunityApi.myCommunities()).length > 0
    const all = SEED
      .filter((v) => joined.includes(v.communityId) && !db.notInterested.includes(`${userId}|${v.id}`) && !blockedBetween(db, userId, stubCreatorId(v.creator)))
      .sort((a, b) => a.minutesAgo - b.minutesAgo)
    const start = cursor ? Number(cursor) : 0
    const page = all.slice(start, start + STUB_FEED_PAGE)
    const next = start + STUB_FEED_PAGE < all.length ? String(start + STUB_FEED_PAGE) : null
    return { items: page.map((v) => card(db, userId, v)), nextCursor: next, allCaughtUp: next === null, joinedNothing: !anyJoined }
  },

  async playback(videoId) {
    await wait()
    const userId = me()
    const v = visible(load(), userId, videoId)
    if (stubVideoFeedControls.failPlayback?.has(videoId)) throw unavailable()
    const base = stubVideoFeedConfig.hlsUrl
    return {
      playlistUrl: base || `/stub-videos/${v.id}.m3u8`,
      expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
      captions: v.captions ? [{ language: 'en', label: 'English', url: `data:text/vtt,${encodeURIComponent('WEBVTT\n\n00:00.000 --> 00:05.000\n' + v.title)}` }] : [],
    }
  },

  async like(videoId) {
    await wait()
    const userId = me()
    if (stubVideoFeedControls.failNextLike) { stubVideoFeedControls.failNextLike = false; throw unavailable() }
    const db = load()
    const v = visible(db, userId, videoId)
    if (!db.likes.includes(`${userId}|${videoId}`)) db.likes.push(`${userId}|${videoId}`)
    save(db)
    return likeResult(db, userId, v)
  },

  async unlike(videoId) {
    await wait()
    const userId = me()
    if (stubVideoFeedControls.failNextLike) { stubVideoFeedControls.failNextLike = false; throw unavailable() }
    const db = load()
    const v = visible(db, userId, videoId)
    db.likes = db.likes.filter((l) => l !== `${userId}|${videoId}`)
    save(db)
    return likeResult(db, userId, v)
  },

  async comments(videoId, cursor) {
    await wait()
    const userId = me()
    const db = load()
    visible(db, userId, videoId)
    const all = db.comments
      .filter((c) => c.videoId === videoId && (!c.isPending || c.authorId === userId) && !blockedBetween(db, userId, c.authorId))
      .sort((a, b) => a.createdAt.localeCompare(b.createdAt))
    const start = cursor ? Number(cursor) : 0
    const items = all.slice(start, start + 50).map(({ authorId, ...c }) => ({ ...c, isMine: authorId === userId }))
    return { items, nextCursor: start + 50 < all.length ? String(start + 50) : null }
  },

  async addComment(videoId, request: PostRequest) {
    await wait()
    const userId = me()
    const db = load()
    visible(db, userId, videoId)
    const body = cleanText(request.body ?? '')
    const issue = textProblem(body, COMMENT_MAX)
    if (issue === 'BodyEmpty') throw problem(400, 'BodyEmpty', 'Write something first.')
    if (issue === 'BodyTooLong') throw problem(400, 'BodyTooLong', "That's too long. Shorten it and try again.")
    const { verdict, personalDetails } = screen(body)
    if (verdict === 'blocked') throw problem(422, 'ContentBlocked', "This can't be posted because it breaks the house rules.")
    if (personalDetails.length > 0 && !request.confirmed)
      throw problem(422, 'PersonalDetailsWarning', 'This looks like it includes personal details (a phone number, email or address). Post it anyway?', { personalDetails })
    const comment = {
      id: `stub-video-comment-${db.comments.length + 1}`, videoId, author: { displayName: stubDisplayNameOf(userId) ?? 'Village member' },
      body, createdAt: new Date().toISOString(), editedAt: null, likeCount: 0, isLiked: false, isMine: true, isPending: verdict === 'flagged', authorId: userId,
    }
    db.comments.push(comment)
    save(db)
    const { authorId: _, ...view } = comment
    return view
  },

  async report(videoId, reason, note) {
    await wait()
    const userId = me()
    const db = load()
    visible(db, userId, videoId)
    if (!REPORT_REASONS.some((r) => r.value === reason)) throw problem(400, 'ReasonInvalid', 'Choose a reason.')
    if ((note ?? '').length > REPORT_NOTE_MAX) throw problem(400, 'NoteTooLong', `Notes can be up to ${REPORT_NOTE_MAX} characters.`)
    if (!db.reports.some((r) => r.userId === userId && r.videoId === videoId))
      db.reports.push({ userId, videoId, reason, note: note?.trim() || null })
    save(db)
  },

  async blockCreator(videoId) {
    await wait()
    const userId = me()
    const db = load()
    const v = visible(db, userId, videoId)
    db.blocks.push([userId, stubCreatorId(v.creator)])
    save(db)
  },

  async notInterested(videoId) {
    await wait()
    const userId = me()
    const db = load()
    visible(db, userId, videoId)
    if (!db.notInterested.includes(`${userId}|${videoId}`)) db.notInterested.push(`${userId}|${videoId}`)
    save(db)
  },

  async undoNotInterested(videoId) {
    await wait()
    const userId = me()
    const db = load()
    db.notInterested = db.notInterested.filter((n) => n !== `${userId}|${videoId}`)
    save(db)
  },
}

/** For tests: what was reported, and likes from other people. */
export const stubVideoReports = () => load().reports
export function stubSetOtherLikes(videoId: string, count: number) {
  const db = load()
  db.extraLikes[videoId] = count
  save(db)
}
