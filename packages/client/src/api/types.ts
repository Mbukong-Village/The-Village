// Request and response shapes of the real API (/api/v1, see SPEC.md and api/Api/Endpoints/Contracts.cs).

export type SignUpRole = 'Parent' | 'Mentor' | 'Specialist'
export const signUpRoles: SignUpRole[] = ['Parent', 'Mentor', 'Specialist']

export interface RegisterRequest {
  email: string
  password: string
  dateOfBirth: string // yyyy-mm-dd
  role: SignUpRole
}

/** 'active': the account can log in now. 'pending_verification': a verification link was emailed
 * (when Auth:RequireEmailVerification is on, or for emails on the Admin list). */
export interface RegisterResult {
  id: string
  status: 'active' | 'pending_verification'
}

export interface UpdateProfileRequest {
  firstName: string
  lastName: string
  displayName: string
  phone?: string
  bio?: string
}

export interface Profile {
  firstName: string | null
  lastName: string | null
  displayName: string | null
  dateOfBirth: string
  phone: string | null
  avatarUrl: string | null
  bio: string | null
  profileCompletedAt: string | null
}

export interface Me {
  id: string
  email: string
  status: 'pending' | 'active' | 'suspended'
  emailVerified: boolean
  /** Only true when the API requires verification and this email isn't verified: then posting waits. */
  mustVerifyEmail: boolean
  roles: string[]
  pendingRoles: string[]
  profileComplete: boolean
  profile: Profile | null
}

// Mirrors the API's problem+json errors: `title` is a machine code (e.g. invalid_credentials),
// `fieldErrors` holds validation messages keyed by field or Identity error code.
// `extras` keeps any other problem fields, such as communityId (NotAMember), personalDetails
// (PersonalDetailsWarning) and retryAfterSeconds (RateLimited).
export class ApiError extends Error {
  readonly status: number
  readonly title: string
  readonly fieldErrors: Record<string, string[]>
  readonly extras: Record<string, unknown>

  constructor(
    status: number, title: string, detail?: string, fieldErrors: Record<string, string[]> = {},
    extras: Record<string, unknown> = {},
  ) {
    super(detail ?? title)
    this.status = status
    this.title = title
    this.fieldErrors = fieldErrors
    this.extras = extras
  }
}

// Family (Sprint 2): /family/children, /family/dashboard and /family/groups.

export interface ChildRequest {
  nickname: string
  birthYear: number
  birthMonth: number // 1–12; for an expected baby, the due month
}

export interface AgeRange {
  key: string
  label: string
}

export interface JourneyStageRef {
  id: number
  name: string
}

export interface Child {
  id: string
  nickname: string
  birthYear: number
  birthMonth: number
  isExpecting: boolean
  ageInMonths: number | null // null while expecting
  ageLabel: string // e.g. "2 years 3 months", "Expecting", "18+"
  ageRange: AgeRange | null // null once 18
  journeyStage: JourneyStageRef | null
  createdAt: string
}

export interface Milestone {
  title: string
  description: string
}

export interface DashboardStage {
  name: string
  summary: string
  milestones: Milestone[]
}

export interface DashboardChild {
  id: string
  nickname: string
  ageLabel: string
  ageRange: AgeRange | null
  stage: DashboardStage | null
}

export interface Dashboard {
  displayName: string | null
  children: DashboardChild[]
}

export interface Group {
  id: string
  name: string
  kind: 'monthly' | 'topic'
  joinedAt: string
}

// A change to the parent's groups: a move (from and to), a join (from null) or a leave (to null).
export interface GroupMove {
  from: string | null
  to: string | null
  movedOn: string // yyyy-mm-dd
}

export interface FamilyGroups {
  groups: Group[]
  recentMoves: GroupMove[]
}

// Communities (GET /communities…). Never members: only a count and the caller's own status.
export type CommunityKind = 'monthly' | 'topic'
/** member · optedOut (left a Monthly community; can rejoin) · canJoin · notEligible (Monthly for another age). */
export type MyStatus = 'member' | 'optedOut' | 'canJoin' | 'notEligible'

export interface Community {
  id: string
  name: string
  description: string | null
  kind: CommunityKind
  ageRanges: string[] // age range keys, e.g. '0-11m'
  memberCount: number
  isMember: boolean
  myStatus: MyStatus
  ageLabel: string | null // Monthly only: 'Expecting', '7 months', '3–5 years'
  createdAt: string
}

export interface CommunityQuery {
  q?: string
  kind?: CommunityKind
  ageRange?: string
  page?: number
  pageSize?: number
}

export interface CommunityPage {
  page: number
  pageSize: number
  total: number
  items: Community[]
}

// Posts (Sprint 4: /communities/{id}/posts, /posts/{id}). Text is plain text: render it as text,
// never as HTML. The author is shown by display name only.

export interface PublicProfile {
  displayName: string
}

/** A picture in a post or comment. The links are short-lived (about 15 minutes): load the item again for new ones. */
export interface PostImage {
  id: string
  width: number
  height: number
  url: string // at most 2048 px on the longer side
  thumbnailUrl: string // at most 400 px
  expiresAt: string
}

export interface Post {
  id: string
  communityId: string
  author: PublicProfile
  body: string
  createdAt: string
  editedAt: string | null // set: show "Edited"
  likeCount: number
  commentCount: number
  isLiked: boolean
  isMine: boolean
  isPending: boolean // awaiting review: only its author sees it
  isLocked: boolean
  isRejected: boolean // a moderator turned it down ("Not approved"): only its author sees it
  rejectionReason: string | null // only ever sent to the author
  isTeam: boolean // written by the Community Team (an Admin): shown with a badge, can't be blocked
  isFormerMember: boolean // written by someone who has since deleted their account: shown as "Former member", can't be blocked
  images: PostImage[] // in order; a post with pictures waits for a moderator
}

// The review queue (Moderators and Admins: /moderation/posts).
export interface ReviewItem {
  id: string
  communityId: string
  communityName: string
  author: PublicProfile
  body: string
  createdAt: string
  editedAt: string | null
  submittedAt: string // the version under review: send it back with the decision
  flaggedByScreening: boolean
  images: PostImage[]
}

// The comment review queue (/moderation/comments): comments with a picture, or flagged by screening.
export interface CommentReviewItem {
  id: string
  postId: string
  communityId: string
  communityName: string
  author: PublicProfile
  body: string
  postBody: string // the post it answers, for context
  createdAt: string
  editedAt: string | null
  submittedAt: string
  flaggedByScreening: boolean
  images: PostImage[]
}

export interface CommentReviewQueue {
  items: CommentReviewItem[]
  nextCursor: string | null
}

export interface CommentReviewDecision {
  commentId: string
  status: 'published' | 'rejected'
}

export interface ReviewQueue {
  items: ReviewItem[] // oldest first
  nextCursor: string | null
}

export interface ReviewDecision {
  postId: string
  status: 'published' | 'rejected'
}

export interface PostPage {
  items: Post[]
  nextCursor: string | null // pass back for the next 20
}

/**
 * confirmed: post even though personal details were found (after PersonalDetailsWarning).
 * imageIds: pictures from uploadImage, in order (4 on a post, 1 on a comment; new posts and comments
 * only); childDeclaration: "any child shown is my own or I have permission", required with pictures.
 */
export interface PostRequest {
  body: string
  confirmed?: boolean
  imageIds?: string[]
  childDeclaration?: boolean
}

export interface Comment {
  id: string
  postId: string
  author: PublicProfile
  body: string
  createdAt: string
  editedAt: string | null
  likeCount: number
  isLiked: boolean
  isMine: boolean
  isPending: boolean // awaiting review: only its author sees it
  isRejected: boolean // only its author sees it
  rejectionReason: string | null
  images: PostImage[]
  isFormerMember: boolean // written by someone who has since deleted their account: can't be blocked
}

export interface CommentPage {
  items: Comment[] // oldest first
  nextCursor: string | null // pass back for the next 50
}

/** After a like or unlike: the new count, and whether I like it now. */
export interface PostLike {
  postId: string
  likeCount: number
  isLiked: boolean
}

export interface CommentLike {
  commentId: string
  likeCount: number
  isLiked: boolean
}

export type PersonalDetail = 'PhoneNumber' | 'EmailAddress' | 'StreetAddress'

export type ReportReason = 'harmful' | 'child_safety' | 'harassment' | 'spam' | 'personal_info' | 'other'

export interface HouseRules {
  version: number
  text: string
  publishedAt: string
  acceptedByMe: boolean
}

// Videos (Sprint 5): uploads go straight from the browser to the video service.

export type VideoStatus = 'awaitingUpload' | 'uploaded' | 'processing' | 'pendingReview' | 'published' | 'rejected' | 'failed'
export type VideoFailure = 'VideoTooLong' | 'VideoTooLarge' | 'NotAVideo' | 'ProcessingFailed' | 'UploadExpired'

export interface Video {
  id: string
  title: string
  description: string | null
  status: VideoStatus
  /** The uploader only. */
  failureCode: VideoFailure | null
  /** Null until the video is ready. */
  thumbnailUrl: string | null
  durationSeconds: number | null
  createdAt: string
  isMine: boolean
  /** The uploader only. */
  rejectionReason: string | null
  author: { displayName: string }
}

export interface StartUploadRequest {
  /** The community the video is shared in: one the uploader has joined. */
  communityId: string
  title: string
  description?: string
  fileName: string
  contentType: string
  sizeBytes: number
  confirmedRights: boolean
  /** Upload even though the title or description looks like it has personal details. */
  confirmed?: boolean
}

export interface VideoUploadStart {
  video: Video
  /** One-time address for the file itself, with how to send it (tus) and the signed headers that allow it. */
  uploadUrl: string
  protocol: string
  uploadHeaders: Record<string, string>
  uploadExpiresAt: string
}

// ---- The swipe feed (SPEC.md Sprint 5, "The swipe feed (web)") ----

/** One video in the home feed: what the card shows, and nothing personal. */
export interface FeedVideo {
  videoId: string
  title: string
  creatorDisplayName: string
  /** For blocking from the feed and the creator's page. */
  creatorId: string
  communityName: string
  thumbnailUrl: string | null
  durationSeconds: number | null
  likeCount: number
  commentCount: number
  isLiked: boolean
  hasCaptions: boolean
}

/** One video, for its page (/videos/:id). Members see only published ones; the uploader sees their own. */
export interface VideoDetails {
  id: string
  title: string
  description: string | null
  status: VideoStatus
  thumbnailUrl: string | null
  durationSeconds: number | null
  createdAt: string
  publishedAt: string | null
  editedAt: string | null
  isMine: boolean
  communityId: string
  communityName: string | null
  author: { displayName: string }
  likeCount: number
  commentCount: number
  viewCount: number
  isLiked: boolean
}

/** The uploader's change to their video: screened again like an upload. */
export interface VideoEditRequest {
  title: string
  description?: string | null
  /** Save even though it looks like it has personal details. */
  confirmed?: boolean
}

/** What a 403 NotAMember carries: the community to join, nothing about the video. */
export interface JoinToWatch {
  communityId: string
  communityName: string
}

export interface FeedPage {
  items: FeedVideo[]
  nextCursor: string | null
  allCaughtUp: boolean // nothing after this page
  joinedNothing: boolean // no communities joined: "Join a community to see videos"
}

export interface CaptionTrack {
  language: string // BCP 47, e.g. "en"
  label: string // e.g. "English"
  url: string // WebVTT
}

/** A signed HLS link and its captions; ask again after expiresAt. */
export interface FeedPlayback {
  playlistUrl: string
  expiresAt: string
  captions: CaptionTrack[]
}

export interface VideoLike {
  videoId: string
  likeCount: number
  isLiked: boolean
}

export interface VideoComment {
  id: string
  videoId: string
  author: PublicProfile
  body: string
  createdAt: string
  editedAt: string | null
  likeCount: number
  isLiked: boolean
  isMine: boolean
  isPending: boolean // awaiting review: only its author sees it
}

export interface VideoCommentPage {
  items: VideoComment[] // oldest first
  nextCursor: string | null
}

/** Per-account settings. */
export interface UserSettings {
  breakReminders: boolean // "Take a break?" after 20 minutes of watching
}

/** "Download my data" (GET /users/me/export): saved as a file as it comes; the app never reads inside it. */
/** One person in the Admin list (GET /users). */
export interface UserSummary {
  id: string
  email: string
  status: Me['status']
  emailVerified: boolean
  roles: string[]
  displayName: string | null
  createdAt: string
  /** Roles asked for at sign-up (Specialist) and waiting for an Admin. */
  pendingRoles: string[]
}

export interface UserPage {
  page: number
  pageSize: number
  total: number
  items: UserSummary[]
}

export interface UserQuery {
  page?: number
  pageSize?: number
  /** Part of an email or display name, any case, at most 200 characters. */
  q?: string
  status?: Me['status']
  /** 'pending': only people with a role request waiting. */
  requests?: 'pending'
}

/** Roles an Admin can give or take away. Admin comes from configuration; the Creator badge has its own reason. */
export const ASSIGNABLE_ROLES = ['Parent', 'Mentor', 'Specialist', 'Moderator'] as const
export type AssignableRole = (typeof ASSIGNABLE_ROLES)[number]

export interface UserStatusChange {
  id: string
  status: Me['status']
}

export interface AccountExport {
  exportedAt: string
  data: Record<string, unknown>
}
