import type { PostApi } from './postApi'
import type { ModerationApi } from './moderationApi'
import { stubDisplayNameOf, stubSignedInUser } from './stubAuthApi'
import { stubCommunityAccess, stubCommunityName } from './stubCommunityApi'
import {
  ApiError, type Comment, type CommentLike, type CommentPage, type CommentReviewItem, type HouseRules, type Me, type Post,
  type PostImage, type PostLike, type PostPage, type PostRequest, type ReportReason, type ReviewItem,
} from './types'
import { COMMENT_MAX, POST_MAX, cleanText, screen, textProblem } from '../lib/postRules'
import { COMMENT_IMAGES_MAX, POST_IMAGES_MAX, imageFileProblem } from '../lib/imageRules'
import { stubDelay, stubStorage } from './stubStorage'
import { stubRegisterPersonalData } from './stubPersonalData'

/*
 * In-browser stand-in for the posts API, used by the page tests. Same rules and error shapes as
 * api/Api/Posting (PostService, EngagementService, PostingRules) and api/Api/Endpoints/PostEndpoints.cs;
 * kept in localStorage.
 * - Members only: a visible community you're not in is 403 NotAMember (with communityId).
 * - Posting, commenting and liking need an active account, a verified email and the current house
 *   rules; archived communities are read-only.
 * - Text is cleaned to plain text (posts 1–2000 characters, comments 1–1000) and screened: blocked
 *   words are refused, flagged ones wait for review (only the author sees them), personal details
 *   need confirming.
 * - Only the author edits or deletes; deleted posts and comments are 404; blocking hides people's
 *   posts and comments both ways (counts still include them, as in the API).
 * - Locked posts and posts awaiting review take no comments; content awaiting review can't be liked.
 * - Likes are idempotent: liking twice or unliking what you don't like changes nothing.
 * - 5 posts and 30 comments an hour per person.
 * - Review (stubModerationApi): like the API's tests, only flagged posts wait for review (the app's
 *   Posting:ReviewAllPosts holds every post). Moderators and Admins approve or reject, never their
 *   own; a rejected post is seen only by its writer, with the reason, and editing it sends it back.
 *   Admins publish Community Team posts, which can't be blocked.
 * Sleep starts with 23 posts from made-up members so "Load more" shows. Its newest post has 55
 * comments (so "Load more comments" shows) and its fifth is locked. Other communities start empty.
 * Comment likes aren't in the API yet: CommentAwaitingReview is the code it should use.
 * Pictures (as the API's ContentImageService): uploadImage checks the type and size and keeps a made-up
 * picture; a post takes 4 and a comment 1, with childDeclaration, only the writer's own unused uploads;
 * anything with a picture waits for review. stubImageControls makes the next upload fail.
 */

interface StubPost {
  id: string
  communityId: string
  authorId: string
  body: string
  createdAt: string
  editedAt: string | null
  deletedAt: string | null
  pending: boolean
  likeCount: number
  commentCount: number // published, undeleted comments
  locked: boolean
  rejected?: boolean
  rejectionReason?: string | null
  submittedAt?: string | null // when it last went into review
  team?: boolean // written as the Community Team (authorId STUB_TEAM_ID)
  imageIds?: string[]
}

interface StubComment {
  id: string
  postId: string
  authorId: string
  body: string
  createdAt: string
  editedAt: string | null
  deletedAt: string | null
  pending: boolean
  likeCount: number
  rejected?: boolean
  rejectionReason?: string | null
  submittedAt?: string | null
  flagged?: boolean
  imageIds?: string[]
}

interface StubImage {
  id: string
  uploaderId: string
  used: boolean
  removed: boolean
}

export interface StubReport {
  target: 'post' | 'comment'
  id: string
  reporterId: string
  reason: ReportReason
  note: string | null
}

interface StubDb {
  posts: StubPost[]
  comments: StubComment[]
  likes: string[] // `${userId}|post|${id}` or `${userId}|comment|${id}`
  blocks: [blocker: string, blocked: string][]
  accepted: Record<string, number> // userId → house rules version
  reports: StubReport[]
  images: StubImage[]
}

const KEY = 'village.stub-posts-v4'
const DELAY_MS = stubDelay(400)
const PAGE_SIZE = 20
const COMMENTS_PAGE_SIZE = 50
const POSTS_PER_HOUR = 5
const COMMENTS_PER_HOUR = 30
const wait = () => new Promise((r) => setTimeout(r, DELAY_MS))

export const STUB_SLEEP_ID = '7e57c0de-0000-4000-8000-000000000001'
/** Sleep's newest post (55 comments) and its locked one. */
export const STUB_BUSY_POST_ID = 'stub-post-sleep-00'
export const STUB_LOCKED_POST_ID = 'stub-post-sleep-04'
const STUB_TEAM_ID = 'stub-team'
/** As the API's FormerMember account: deleted accounts' published posts and comments are handed to it. */
export const STUB_FORMER_MEMBER_ID = 'stub-former-member'

export const STUB_HOUSE_RULES = {
  version: 2,
  // The same text as the API's current version (api/Api/Data/RulesSeed.cs HouseRules).
  text: "The Village house rules\n\n1. Be kind. Disagree with ideas, never with people. No bullying, shaming or name-calling.\n2. Keep children safe and private. Share a picture of a child only if they're your own or you have their parent's permission, and tick the box that says so; a moderator checks every picture before anyone else sees it. Never share a child's full name, school, address or anything else that shows who they are or where to find them, in words or in a picture (a school badge, a street sign, a house number).\n3. Keep it about parenting and family life. No selling, advertising or spam.\n4. Share experience, not diagnoses. Tips from other parents don't replace advice from a doctor, health visitor or other professional. In an emergency, call your local emergency number.\n5. Respect privacy. What people share here stays here: don't screenshot it or post it elsewhere.\n6. Report, don't retaliate. If something doesn't feel right, use Report and our moderators will look at it.\n\nBreaking these rules can mean your posts are removed or your account is suspended.",
  publishedAt: '2026-12-24T00:00:00+00:00',
}

// Made-up members of Sleep (not stub accounts, so their posts are never "mine").
const SEED_AUTHORS = ['Sam', 'Priya', 'Jordan', 'Mei', 'Tomás', 'Aisha', 'Lee']
const SEED_TEXTS = [
  'Any tips for getting a 7-month-old to nap longer than 30 minutes?',
  'We moved bedtime 30 minutes earlier and it helped a lot.',
  'White noise has been a lifesaver for us.',
  'Does anyone else have an early riser? 5am every day here.',
  'Night weaning: gradual or all at once? What worked for you?',
]
const SEED_REPLIES = ['Same here!', 'This worked for us too.', 'Thanks for sharing.', 'Hang in there, it gets better.']
const seedCommentCount = (i: number) => (i === 0 ? 55 : (i * 2) % 5)

function seed(): Pick<StubDb, 'posts' | 'comments'> {
  const start = Date.parse('2026-12-08T20:00:00Z')
  const posts: StubPost[] = Array.from({ length: 23 }, (_, i) => ({
    id: `stub-post-sleep-${String(i).padStart(2, '0')}`,
    communityId: STUB_SLEEP_ID,
    authorId: `stub-author-${i % SEED_AUTHORS.length}`,
    body: `${SEED_TEXTS[i % SEED_TEXTS.length]} (${i + 1})`,
    createdAt: new Date(start - i * 3_600_000).toISOString(),
    editedAt: i === 2 ? new Date(start - i * 3_600_000 + 600_000).toISOString() : null,
    deletedAt: null,
    pending: false,
    likeCount: (i * 3) % 11,
    commentCount: seedCommentCount(i),
    locked: i === 4,
  }))
  const comments = posts.flatMap((p, i) => Array.from({ length: seedCommentCount(i) }, (_, n): StubComment => ({
    id: `stub-comment-${String(i).padStart(2, '0')}-${String(n).padStart(2, '0')}`,
    postId: p.id,
    authorId: `stub-author-${(i + n + 1) % SEED_AUTHORS.length}`,
    body: `${SEED_REPLIES[n % SEED_REPLIES.length]} (${n + 1})`,
    createdAt: new Date(Date.parse(p.createdAt) + (n + 1) * 60_000).toISOString(),
    editedAt: null,
    deletedAt: null,
    pending: false,
    likeCount: n % 3,
  })))
  return { posts, comments }
}

function load(): StubDb {
  const raw = stubStorage().getItem(KEY)
  if (raw) return JSON.parse(raw) as StubDb
  const db: StubDb = { ...seed(), likes: [], blocks: [], accepted: {}, reports: [], images: [] }
  save(db)
  return db
}
const save = (db: StubDb) => stubStorage().setItem(KEY, JSON.stringify(db))

/**
 * Deleting an account, as the API does: published posts and comments that still have text are handed to
 * Former member (without pictures); the rest of theirs is removed, a removed post with its comments.
 */
export function stubHandToFormerMember(userId: string) {
  const db = load()
  const kept = (x: { authorId: string; pending: boolean; rejected?: boolean; deletedAt: string | null; body: string }) =>
    !x.pending && !x.rejected && !x.deletedAt && x.body.trim() !== ''
  const goneComments = db.comments.filter((c) => c.authorId === userId && !kept(c))
  for (const c of goneComments) {
    const post = db.posts.find((p) => p.id === c.postId)
    if (post && !c.pending && !c.rejected && !c.deletedAt) post.commentCount = Math.max(0, post.commentCount - 1)
  }
  const gonePosts = new Set(db.posts.filter((p) => p.authorId === userId && !kept(p)).map((p) => p.id))
  db.comments = db.comments.filter((c) => !goneComments.includes(c) && !gonePosts.has(c.postId))
  db.posts = db.posts.filter((p) => !gonePosts.has(p.id))
  for (const item of [...db.posts, ...db.comments]) if (item.authorId === userId) { item.authorId = STUB_FORMER_MEMBER_ID; item.imageIds = [] }
  db.images = db.images.filter((i) => i.uploaderId !== userId)
  // Their likes come off the counts.
  for (const key of db.likes.filter((k) => k.startsWith(`${userId}|`))) {
    const [, kind, id] = key.split('|')
    const item = kind === 'post' ? db.posts.find((p) => p.id === id) : db.comments.find((c) => c.id === id)
    if (item) item.likeCount = Math.max(0, item.likeCount - 1)
  }
  db.likes = db.likes.filter((k) => !k.startsWith(`${userId}|`))
  db.blocks = db.blocks.filter(([a, b]) => a !== userId && b !== userId)
  save(db)
}

stubRegisterPersonalData('posts', {
  export: (userId) => {
    const db = load()
    return {
      posts: db.posts.filter((p) => p.authorId === userId).map(({ id, communityId, body, createdAt }) => ({ id, communityId, body, createdAt })),
      comments: db.comments.filter((c) => c.authorId === userId).map(({ id, postId, body, createdAt }) => ({ id, postId, body, createdAt })),
    }
  },
  remove: stubHandToFormerMember,
})

const problem = (status: number, code: string, detail: string, extras: Record<string, unknown> = {}) =>
  new ApiError(status, code, detail, {}, extras)
const postRejected = () => problem(409, 'PostRejected', "This post wasn't approved by the moderators.")
const postNotFound = () => problem(404, 'PostNotFound', "This post isn't available.")
const commentNotFound = () => problem(404, 'CommentNotFound', "This comment isn't available.")
const notAuthor = () => problem(403, 'NotAuthor', 'Only the person who wrote this can change it.')
const notAMember = (communityId: string) =>
  problem(403, 'NotAMember', 'Only members of this community can see or add posts. Join the community first.', { communityId })

function me(): Me {
  const user = stubSignedInUser()
  if (!user) throw new ApiError(401, 'unauthorized')
  if (!user.roles.some((r) => ['Parent', 'Mentor', 'Specialist', 'Moderator', 'Admin'].includes(r))) throw new ApiError(403, 'forbidden')
  return user
}

const seedName = (authorId: string) => SEED_AUTHORS[Number(authorId.replace('stub-author-', ''))]
const displayName = (authorId: string) =>
  authorId === STUB_TEAM_ID ? 'Community Team' : authorId === STUB_FORMER_MEMBER_ID ? 'Former member' : (authorId.startsWith('stub-author-') ? seedName(authorId) : stubDisplayNameOf(authorId)) ?? 'Village member'

// Blocks hide people from each other in both directions.
const hiddenFrom = (db: StubDb, userId: string) =>
  new Set(db.blocks.flatMap(([a, b]) => (a === userId ? [b] : b === userId ? [a] : [])))

// Pending and rejected items are seen only by their author.
const canSee = (item: { deletedAt: string | null; authorId: string; pending: boolean; rejected?: boolean }, userId: string, hidden: Set<string>) =>
  !item.deletedAt && !hidden.has(item.authorId) && ((!item.pending && !item.rejected) || item.authorId === userId)

// Reading a community: not visible → 404; not a member → 403 NotAMember (archived: 404).
function readAccess(communityId: string) {
  const access = stubCommunityAccess(communityId)
  if (!access.visible) throw problem(404, 'CommunityNotFound', 'Community not found.')
  if (!access.member) throw access.archived ? problem(404, 'CommunityNotFound', 'Community not found.') : notAMember(communityId)
  return access
}

function writeCheck(user: Me, db: StubDb, archived: boolean) {
  if (archived) throw problem(403, 'CommunityArchived', 'This community is archived, so it can be read but not added to.')
  if (user.status === 'suspended') throw problem(403, 'AccountSuspended', "Your account is suspended, so you can't post right now.")
  if (!user.emailVerified) throw problem(403, 'EmailUnverified', 'Verify your email address to post.')
  if (db.accepted[user.id] !== STUB_HOUSE_RULES.version) throw problem(403, 'HouseRulesNotAccepted', 'Read and accept the house rules to post.')
}

// A post this user may see: hidden ones are 404 before membership is checked, so nothing leaks.
function readable(db: StubDb, user: Me, id: string): { post: StubPost; archived: boolean } {
  const post = db.posts.find((p) => p.id === id)
  if (!post || !canSee(post, user.id, hiddenFrom(db, user.id))) throw postNotFound()
  try {
    return { post, archived: readAccess(post.communityId).archived }
  } catch (e) {
    throw e instanceof ApiError && e.title === 'NotAMember' ? e : postNotFound()
  }
}

// A comment this user may see, on a post they may see. A hidden post makes its comments 404 too.
function readableComment(db: StubDb, user: Me, id: string): { comment: StubComment; post: StubPost; archived: boolean } {
  const comment = db.comments.find((c) => c.id === id)
  if (!comment || !canSee(comment, user.id, hiddenFrom(db, user.id))) throw commentNotFound()
  try {
    return { comment, ...readable(db, user, comment.postId) }
  } catch (e) {
    throw e instanceof ApiError && e.title === 'NotAMember' ? e : commentNotFound()
  }
}

// Cleans and screens; returns the text to save and whether it waits for review. Text is optional with pictures.
function prepare(request: PostRequest, max: number, hasImages = false): { body: string; pending: boolean; flagged: boolean } {
  const body = cleanText(request.body ?? '')
  if (body === '' && hasImages) return { body, pending: false, flagged: false }
  const issue = textProblem(body, max)
  if (issue === 'BodyEmpty') throw problem(400, 'BodyEmpty', 'Write something first.')
  if (issue === 'BodyTooLong') throw problem(400, 'BodyTooLong', "That's too long. Shorten it and try again.")
  const { verdict, personalDetails } = screen(body)
  if (verdict === 'blocked') throw problem(422, 'ContentBlocked', "This can't be posted because it breaks the house rules.")
  if (personalDetails.length > 0 && !request.confirmed)
    throw problem(422, 'PersonalDetailsWarning',
      'This looks like it includes personal details (a phone number, email or address). Post it anyway?', { personalDetails })
  return { body, pending: verdict === 'flagged', flagged: verdict === 'flagged' }
}

// The writer's own unused uploads, each once; checked before anything is saved.
function claimImages(db: StubDb, user: Me, request: PostRequest, max: number): string[] {
  const ids = request.imageIds ?? []
  if (ids.length > max) throw problem(400, 'TooManyImages', "That's too many pictures: up to 4 on a post and 1 on a comment.")
  if (ids.length > 0 && !request.childDeclaration)
    throw problem(400, 'ImagesNotDeclared', 'Confirm that any child shown is your own or that you have permission to share them.')
  const images = ids.map((id) => db.images.find((i) => i.id === id && i.uploaderId === user.id && !i.used && !i.removed))
  if (new Set(ids).size !== ids.length || images.some((i) => !i))
    throw problem(400, 'ImageNotAvailable', "One of the pictures can't be used. Add it again.")
  for (const image of images) image!.used = true
  return ids
}

const stubImage = (id: string): PostImage => ({
  id, width: 800, height: 600, url: `https://images.stub.test/${id}.jpg`, thumbnailUrl: `https://images.stub.test/${id}-thumb.jpg`,
  expiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
})
const imagesOf = (db: StubDb, ids: string[] | undefined) =>
  (ids ?? []).filter((id) => !db.images.find((i) => i.id === id)?.removed).map(stubImage)
const removeImages = (db: StubDb, ids: string[] | undefined) => {
  for (const image of db.images) if (ids?.includes(image.id)) image.removed = true
}

let nextUploadFailure: ApiError | undefined
/** For tests: make the next uploadImage fail with this code (e.g. 'StoreUnavailable', 'NotAnImage'). */
export const stubImageControls = {
  failNextUpload(code: string, status = 400) { nextUploadFailure = new ApiError(status, code) },
  reset() { nextUploadFailure = undefined },
}

// 429 with retryAfterSeconds once `limit` items were written in the last hour.
function hourlyLimit(times: string[], limit: number) {
  const hourAgo = Date.now() - 3_600_000
  const recent = times.map((t) => Date.parse(t)).filter((t) => t > hourAgo).sort((a, b) => a - b)
  if (recent.length >= limit)
    throw problem(429, 'RateLimited', "You've posted a lot in the last hour. Take a break and try again later.",
      { retryAfterSeconds: Math.max(1, Math.ceil((recent[recent.length - limit] + 3_600_000 - Date.now()) / 1000)) })
}

const likeKey = (userId: string, kind: 'post' | 'comment', id: string) => `${userId}|${kind}|${id}`

// Adds or removes one like; returns the change to the count (0 when nothing changed).
function setLike(db: StubDb, key: string, like: boolean): number {
  const has = db.likes.includes(key)
  if (like === has) return 0
  db.likes = like ? [...db.likes, key] : db.likes.filter((k) => k !== key)
  return like ? 1 : -1
}

const toPost = (db: StubDb, p: StubPost, userId: string): Post => ({
  id: p.id, communityId: p.communityId, author: { displayName: displayName(p.authorId) }, body: p.body,
  createdAt: p.createdAt, editedAt: p.editedAt, likeCount: p.likeCount, commentCount: p.commentCount,
  isLiked: db.likes.includes(likeKey(userId, 'post', p.id)), isMine: p.authorId === userId, isPending: p.pending,
  isLocked: p.locked, isRejected: !!p.rejected,
  rejectionReason: p.rejected && p.authorId === userId ? (p.rejectionReason ?? null) : null, isTeam: !!p.team,
  images: imagesOf(db, p.imageIds), isFormerMember: p.authorId === STUB_FORMER_MEMBER_ID,
})

const toComment = (db: StubDb, c: StubComment, userId: string): Comment => ({
  id: c.id, postId: c.postId, author: { displayName: displayName(c.authorId) }, body: c.body,
  createdAt: c.createdAt, editedAt: c.editedAt, likeCount: c.likeCount,
  isLiked: db.likes.includes(likeKey(userId, 'comment', c.id)), isMine: c.authorId === userId, isPending: c.pending,
  isRejected: !!c.rejected, rejectionReason: c.rejected && c.authorId === userId ? (c.rejectionReason ?? null) : null,
  images: imagesOf(db, c.imageIds), isFormerMember: c.authorId === STUB_FORMER_MEMBER_ID,
})

const newest = (a: StubPost, b: StubPost) => b.createdAt.localeCompare(a.createdAt) || b.id.localeCompare(a.id)
const oldest = (a: StubComment, b: StubComment) => a.createdAt.localeCompare(b.createdAt) || a.id.localeCompare(b.id)

// One page after `cursor` (the last item's id), and the cursor for the next page.
function pageOf<T extends { id: string }>(all: T[], cursor: string | null | undefined, size: number) {
  const start = cursor ? all.findIndex((x) => x.id === cursor) + 1 : 0
  const page = all.slice(start, start + size)
  return { page, next: start + size < all.length ? page[page.length - 1].id : null }
}

function report(db: StubDb, user: Me, target: StubReport['target'], id: string, reason: ReportReason, note?: string) {
  if (!db.reports.some((r) => r.target === target && r.id === id && r.reporterId === user.id)) {
    db.reports.push({ target, id, reporterId: user.id, reason, note: note?.trim() || null })
    save(db)
  }
}

function block(db: StubDb, user: Me, authorId: string) {
  if (authorId === user.id) throw problem(403, 'CannotBlockSelf', "You can't block yourself.")
  if (authorId === STUB_TEAM_ID)
    throw problem(403, 'CannotBlockTeam', "Community Team posts can't be blocked. Report it if something is wrong.")
  if (authorId === STUB_FORMER_MEMBER_ID)
    throw problem(403, 'CannotBlockFormerMember', "Former members can't be blocked. Report it if something is wrong.")
  if (!db.blocks.some(([a, b]) => a === user.id && b === authorId)) {
    db.blocks.push([user.id, authorId])
    save(db)
  }
}

async function likePost(id: string, like: boolean): Promise<PostLike> {
  await wait()
  const user = me()
  const db = load()
  const { post, archived } = readable(db, user, id)
  writeCheck(user, db, archived)
  if (post.pending) throw problem(409, 'PostAwaitingReview', "This post is waiting for review, so it can't be liked yet.")
  if (post.rejected) throw postRejected()
  post.likeCount += setLike(db, likeKey(user.id, 'post', id), like)
  save(db)
  return { postId: id, likeCount: post.likeCount, isLiked: like }
}

async function likeComment(id: string, like: boolean): Promise<CommentLike> {
  await wait()
  const user = me()
  const db = load()
  const { comment, archived } = readableComment(db, user, id)
  writeCheck(user, db, archived)
  if (comment.pending) throw problem(409, 'CommentAwaitingReview', "This comment is waiting for review, so it can't be liked yet.")
  comment.likeCount += setLike(db, likeKey(user.id, 'comment', id), like)
  save(db)
  return { commentId: id, likeCount: comment.likeCount, isLiked: like }
}

export const stubPostApi: PostApi = {
  async postFeed(communityId: string, cursor?: string | null): Promise<PostPage> {
    await wait()
    const user = me()
    readAccess(communityId)
    const db = load()
    const hidden = hiddenFrom(db, user.id)
    const all = db.posts.filter((p) => p.communityId === communityId && canSee(p, user.id, hidden)).sort(newest)
    const { page, next } = pageOf(all, cursor, PAGE_SIZE)
    return { items: page.map((p) => toPost(db, p, user.id)), nextCursor: next }
  },

  async getPost(id: string) {
    await wait()
    const user = me()
    const db = load()
    return toPost(db, readable(db, user, id).post, user.id)
  },

  async createPost(communityId: string, request: PostRequest) {
    await wait()
    const user = me()
    const { archived } = readAccess(communityId)
    const db = load()
    writeCheck(user, db, archived)
    const count = request.imageIds?.length ?? 0
    const prepared = prepare(request, POST_MAX, count > 0)
    hourlyLimit(db.posts.filter((p) => p.authorId === user.id).map((p) => p.createdAt), POSTS_PER_HOUR)
    const imageIds = claimImages(db, user, request, POST_IMAGES_MAX)
    const pending = prepared.pending || imageIds.length > 0 // every picture is checked
    const now = new Date().toISOString()
    const post: StubPost = {
      id: crypto.randomUUID(), communityId, authorId: user.id, body: prepared.body, createdAt: now, editedAt: null,
      deletedAt: null, pending, likeCount: 0, commentCount: 0, locked: false, submittedAt: pending ? now : null, imageIds,
    }
    db.posts.push(post)
    save(db)
    return toPost(db, post, user.id)
  },

  async editPost(id: string, request: PostRequest) {
    await wait()
    const user = me()
    const db = load()
    const { post, archived } = readable(db, user, id)
    if (post.authorId !== user.id) throw notAuthor()
    writeCheck(user, db, archived)
    const { body, pending } = prepare(request, POST_MAX, (post.imageIds?.length ?? 0) > 0)
    // An edit can't take a post out of review; editing a rejected one sends it back for review.
    const toReview = post.pending || pending || !!post.rejected
    post.body = body
    post.editedAt = new Date().toISOString()
    if (toReview) Object.assign(post, { pending: true, rejected: false, rejectionReason: null, submittedAt: post.editedAt })
    save(db)
    return toPost(db, post, user.id)
  },

  async deletePost(id: string) {
    await wait()
    const user = me()
    const db = load()
    const post = db.posts.find((p) => p.id === id && !p.deletedAt)
    if (!post) throw postNotFound()
    if (post.authorId !== user.id) {
      readable(db, user, id)
      throw notAuthor()
    }
    post.deletedAt = new Date().toISOString()
    removeImages(db, [...(post.imageIds ?? []), ...db.comments.filter((c) => c.postId === id).flatMap((c) => c.imageIds ?? [])])
    save(db)
  },

  async reportPost(id: string, reason: ReportReason, note?: string) {
    await wait()
    const user = me()
    const db = load()
    readable(db, user, id)
    report(db, user, 'post', id, reason, note)
  },

  async blockAuthor(postId: string) {
    await wait()
    const user = me()
    const db = load()
    block(db, user, readable(db, user, postId).post.authorId)
  },

  async comments(postId: string, cursor?: string | null): Promise<CommentPage> {
    await wait()
    const user = me()
    const db = load()
    readable(db, user, postId)
    const hidden = hiddenFrom(db, user.id)
    const all = db.comments.filter((c) => c.postId === postId && canSee(c, user.id, hidden)).sort(oldest)
    const { page, next } = pageOf(all, cursor, COMMENTS_PAGE_SIZE)
    return { items: page.map((c) => toComment(db, c, user.id)), nextCursor: next }
  },

  async addComment(postId: string, request: PostRequest) {
    await wait()
    const user = me()
    const db = load()
    const { post, archived } = readable(db, user, postId)
    writeCheck(user, db, archived)
    if (post.locked) throw problem(409, 'PostLocked', "This post is locked, so it can't take new comments.")
    if (post.pending) throw problem(409, 'PostAwaitingReview', "This post is waiting for review, so it can't take comments yet.")
    if (post.rejected) throw postRejected()
    const count = request.imageIds?.length ?? 0
    const prepared = prepare(request, COMMENT_MAX, count > 0)
    hourlyLimit(db.comments.filter((c) => c.authorId === user.id).map((c) => c.createdAt), COMMENTS_PER_HOUR)
    const imageIds = claimImages(db, user, request, COMMENT_IMAGES_MAX)
    const pending = prepared.pending || imageIds.length > 0
    const now = new Date().toISOString()
    const comment: StubComment = {
      id: crypto.randomUUID(), postId, authorId: user.id, body: prepared.body, createdAt: now, editedAt: null,
      deletedAt: null, pending, likeCount: 0, submittedAt: pending ? now : null, flagged: prepared.flagged, imageIds,
    }
    db.comments.push(comment)
    if (!pending) post.commentCount += 1
    save(db)
    return toComment(db, comment, user.id)
  },

  async editComment(id: string, request: PostRequest) {
    await wait()
    const user = me()
    const db = load()
    const { comment, post, archived } = readableComment(db, user, id)
    if (comment.authorId !== user.id) throw notAuthor()
    writeCheck(user, db, archived)
    const { body, pending, flagged } = prepare(request, COMMENT_MAX, (comment.imageIds?.length ?? 0) > 0)
    if (!comment.pending && !comment.rejected && pending) post.commentCount -= 1 // flagged on edit: out of the count until approved
    comment.body = body
    comment.editedAt = new Date().toISOString()
    // Editing a rejected comment sends it back for review, as for posts.
    if (pending || comment.rejected || comment.pending)
      Object.assign(comment, { pending: true, rejected: false, rejectionReason: null, submittedAt: comment.editedAt, flagged })
    save(db)
    return toComment(db, comment, user.id)
  },

  async deleteComment(id: string) {
    await wait()
    const user = me()
    const db = load()
    const comment = db.comments.find((c) => c.id === id && !c.deletedAt)
    if (!comment) throw commentNotFound()
    if (comment.authorId !== user.id) {
      readableComment(db, user, id)
      throw notAuthor()
    }
    comment.deletedAt = new Date().toISOString()
    removeImages(db, comment.imageIds)
    const post = db.posts.find((p) => p.id === comment.postId)
    if (post && !comment.pending && !comment.rejected) post.commentCount -= 1
    save(db)
  },

  likePost: (id: string) => likePost(id, true),
  unlikePost: (id: string) => likePost(id, false),
  likeComment: (id: string) => likeComment(id, true),
  unlikeComment: (id: string) => likeComment(id, false),

  async reportComment(id: string, reason: ReportReason, note?: string) {
    await wait()
    const user = me()
    const db = load()
    readableComment(db, user, id)
    report(db, user, 'comment', id, reason, note)
  },

  async blockCommentAuthor(commentId: string) {
    await wait()
    const user = me()
    const db = load()
    block(db, user, readableComment(db, user, commentId).comment.authorId)
  },

  async uploadImage(file: File, onProgress?: (sent: number, total: number) => void, signal?: AbortSignal): Promise<PostImage> {
    if (signal?.aborted) throw new ApiError(0, 'cancelled')
    onProgress?.(0, file.size)
    await wait()
    if (signal?.aborted) throw new ApiError(0, 'cancelled')
    const user = me()
    const db = load()
    writeCheck(user, db, false)
    const issue = imageFileProblem(file)
    if (issue === 'TypeNotAllowed') throw problem(415, issue, 'Choose a JPEG, PNG or WebP picture.')
    if (issue === 'ImageEmpty') throw problem(400, issue, 'That file is empty.')
    if (issue === 'ImageTooLarge') throw problem(413, issue, 'Pictures can be up to 10 MB.')
    if (nextUploadFailure) {
      const failure = nextUploadFailure
      nextUploadFailure = undefined
      throw failure
    }
    const image: StubImage = { id: crypto.randomUUID(), uploaderId: user.id, used: false, removed: false }
    db.images.push(image)
    save(db)
    onProgress?.(file.size, file.size)
    return stubImage(image.id)
  },

  async houseRules(): Promise<HouseRules> {
    await wait()
    const user = me()
    return { ...STUB_HOUSE_RULES, acceptedByMe: load().accepted[user.id] === STUB_HOUSE_RULES.version }
  },

  async acceptHouseRules(version: number): Promise<HouseRules> {
    await wait()
    const user = me()
    if (version !== STUB_HOUSE_RULES.version)
      throw problem(409, 'HouseRulesOutdated', 'The house rules have changed. Read the latest version first.')
    const db = load()
    db.accepted[user.id] = version
    save(db)
    return { ...STUB_HOUSE_RULES, acceptedByMe: true }
  },
}

/** For tests: the reports the stub has recorded. */
export const stubReports = () => load().reports

// ---- The team's tools ----

const isModerator = (user: Me) => user.roles.includes('Moderator') || user.roles.includes('Admin')
const notModerator = () => problem(403, 'NotModerator', 'Only Moderators and Admins can do this.')

async function decide(id: string, submittedAt: string, decision: 'published' | 'rejected', reason?: string) {
  await wait()
  const user = me()
  if (!isModerator(user)) throw notModerator()
  const cleaned = reason?.trim() || null
  if (decision === 'rejected' && cleaned && cleaned.length > 500)
    throw problem(400, 'ReasonTooLong', 'Keep the reason to 500 characters or fewer.')
  const db = load()
  const post = db.posts.find((p) => p.id === id)
  if (!post || post.deletedAt) throw postNotFound()
  if (post.authorId === user.id) throw problem(403, 'CannotReviewOwn', "You can't review your own post.")
  if (!post.pending) throw problem(409, 'NotAwaitingReview', "This post isn't waiting for review any more.")
  if (post.submittedAt !== submittedAt)
    throw problem(409, 'ChangedDuringReview', 'The writer changed this post while you were reviewing it. Look at the new version.')
  Object.assign(post, decision === 'published'
    ? { pending: false, rejected: false, rejectionReason: null }
    : { pending: false, rejected: true, rejectionReason: cleaned })
  save(db)
  return { postId: id, status: decision }
}

async function decideComment(id: string, submittedAt: string, decision: 'published' | 'rejected', reason?: string) {
  await wait()
  const user = me()
  if (!isModerator(user)) throw notModerator()
  const cleaned = reason?.trim() || null
  if (decision === 'rejected' && cleaned && cleaned.length > 500)
    throw problem(400, 'ReasonTooLong', 'Keep the reason to 500 characters or fewer.')
  const db = load()
  const comment = db.comments.find((c) => c.id === id)
  if (!comment || comment.deletedAt) throw commentNotFound()
  if (comment.authorId === user.id) throw problem(403, 'CannotReviewOwn', "You can't review your own post or comment.")
  if (!comment.pending) throw problem(409, 'NotAwaitingReview', "This post isn't waiting for review any more.")
  if (comment.submittedAt !== submittedAt)
    throw problem(409, 'ChangedDuringReview', 'The writer changed this post while you were reviewing it. Look at the new version.')
  Object.assign(comment, decision === 'published'
    ? { pending: false, rejected: false, rejectionReason: null }
    : { pending: false, rejected: true, rejectionReason: cleaned })
  const post = db.posts.find((p) => p.id === comment.postId)
  if (post && decision === 'published') post.commentCount += 1
  save(db)
  return { commentId: id, status: decision }
}

export const stubModerationApi: ModerationApi = {
  async reviewQueue(cursor?: string | null) {
    await wait()
    const user = me()
    if (!isModerator(user)) throw notModerator()
    const db = load()
    const all = db.posts.filter((p) => p.pending && !p.deletedAt && p.submittedAt)
      .sort((a, b) => a.submittedAt!.localeCompare(b.submittedAt!) || a.id.localeCompare(b.id))
    const { page, next } = pageOf(all, cursor, PAGE_SIZE)
    const items = page.map((p): ReviewItem => ({
      id: p.id, communityId: p.communityId, communityName: stubCommunityName(p.communityId) ?? 'Community',
      author: { displayName: displayName(p.authorId) }, body: p.body, createdAt: p.createdAt, editedAt: p.editedAt,
      submittedAt: p.submittedAt!, flaggedByScreening: (p.imageIds?.length ?? 0) === 0, images: imagesOf(db, p.imageIds),
    }))
    return { items, nextCursor: next }
  },

  approvePost: (id: string, submittedAt: string) => decide(id, submittedAt, 'published'),
  rejectPost: (id: string, submittedAt: string, reason?: string) => decide(id, submittedAt, 'rejected', reason),

  async commentReviewQueue(cursor?: string | null) {
    await wait()
    const user = me()
    if (!isModerator(user)) throw notModerator()
    const db = load()
    const all = db.comments.filter((c) => c.pending && !c.deletedAt && c.submittedAt
      && !db.posts.find((p) => p.id === c.postId)?.deletedAt)
      .sort((a, b) => a.submittedAt!.localeCompare(b.submittedAt!) || a.id.localeCompare(b.id))
    const { page, next } = pageOf(all, cursor, PAGE_SIZE)
    const items = page.map((c): CommentReviewItem => {
      const post = db.posts.find((p) => p.id === c.postId)!
      return {
        id: c.id, postId: c.postId, communityId: post.communityId, communityName: stubCommunityName(post.communityId) ?? 'Community',
        author: { displayName: displayName(c.authorId) }, body: c.body, postBody: post.body, createdAt: c.createdAt,
        editedAt: c.editedAt, submittedAt: c.submittedAt!, flaggedByScreening: !!c.flagged, images: imagesOf(db, c.imageIds),
      }
    })
    return { items, nextCursor: next }
  },

  approveComment: (id: string, submittedAt: string) => decideComment(id, submittedAt, 'published'),
  rejectComment: (id: string, submittedAt: string, reason?: string) => decideComment(id, submittedAt, 'rejected', reason),

  async publishTeamPost(communityId: string, text: string) {
    await wait()
    const user = me()
    if (!user.roles.includes('Admin')) throw new ApiError(403, 'forbidden')
    if (!stubCommunityName(communityId)) throw problem(404, 'CommunityNotFound', 'Community not found.')
    const body = cleanText(text ?? '')
    const issue = textProblem(body, POST_MAX)
    if (issue === 'BodyEmpty') throw problem(400, 'BodyEmpty', 'Write something first.')
    if (issue === 'BodyTooLong') throw problem(400, 'BodyTooLong', "That's too long. Shorten it and try again.")
    const db = load()
    const post: StubPost = {
      id: crypto.randomUUID(), communityId, authorId: STUB_TEAM_ID, body, createdAt: new Date().toISOString(),
      editedAt: null, deletedAt: null, pending: false, likeCount: 0, commentCount: 0, locked: false, team: true,
    }
    db.posts.push(post)
    save(db)
    return toPost(db, post, user.id)
  },
}
