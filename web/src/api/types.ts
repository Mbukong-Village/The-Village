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

/** confirmed: post even though personal details were found (after PersonalDetailsWarning). */
export interface PostRequest {
  body: string
  confirmed?: boolean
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

export type ReportReason = 'harmful' | 'harassment' | 'spam' | 'personal_info' | 'other'

export interface HouseRules {
  version: number
  text: string
  publishedAt: string
  acceptedByMe: boolean
}
