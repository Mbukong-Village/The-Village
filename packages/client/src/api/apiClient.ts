import type { AdminUserApi } from './adminUserApi'
import type { AuthApi } from './authApi'
import type { CommunityApi } from './communityApi'
import type { FamilyApi } from './familyApi'
import type { PostApi } from './postApi'
import type { ModerationApi } from './moderationApi'
import type { VideoApi } from './videoApi'
import { sendImage } from './uploadFile'
import {
  type AccountExport, type AssignableRole, type UserPage, type UserQuery, type UserStatusChange,
  ApiError, type Child, type ChildRequest, type Community, type CommunityPage, type CommunityQuery, type Dashboard, type FamilyGroups, type Me, type RegisterRequest,
  type RegisterResult,  type UpdateProfileRequest, type HouseRules, type Post, type PostPage, type PostRequest,
  type ReportReason, type Comment, type CommentLike, type CommentPage, type PostLike, type ReviewDecision, type ReviewQueue,
  type CommentReviewDecision, type CommentReviewQueue, type PostImage,
  type StartUploadRequest, type Video, type VideoUploadStart,
} from './types'

/*
 * The one place the web app talks to the API (/api/v1, see SPEC.md).
 * Requests carry the HttpOnly auth cookie (credentials: 'include'); login asks for a cookie
 * session with ?useCookies=true. Failed responses become ApiError, using the API's
 * problem+json title (e.g. invalid_credentials) and validation errors when present.
 */
export function createApiClient(
  baseUrl: string, fetchFn: typeof fetch = (...args) => fetch(...args),
): AuthApi & FamilyApi & CommunityApi & PostApi & ModerationApi & AdminUserApi & Omit<VideoApi, 'sendFile'> {
  const request = createRequest(baseUrl, fetchFn)

  return {
    register: (req: RegisterRequest) => request<RegisterResult>('POST', '/auth/register', req),
    verifyEmail: (userId: string, token: string) => request('POST', '/auth/verify-email', { userId, token }),
    login: (email: string, password: string) => request('POST', '/auth/login?useCookies=true', { email, password }),
    logout: () => request('POST', '/auth/logout'),
    async getMe() {
      try {
        return await request<Me>('GET', '/users/me')
      } catch (err) {
        if (err instanceof ApiError && err.status === 401) return null
        throw err
      }
    },
    updateProfile: (req: UpdateProfileRequest) => request<Me>('PUT', '/users/me', req),
    deleteAccount: (password: string) => request('DELETE', '/users/me', { password }),
    exportData: () => request<AccountExport>('GET', '/users/me/export'),

    listUsers: (query: UserQuery = {}) => request<UserPage>('GET', `/users${userQueryString(query)}`),
    setUserStatus: (id: string, status: 'suspended' | 'active', reason: string) =>
      request<UserStatusChange>('PATCH', `/users/${encodeURIComponent(id)}/status`, { status, reason }),
    setUserRoles: (id: string, roles: AssignableRole[]) =>
      request<Me>('PUT', `/users/${encodeURIComponent(id)}/roles`, roles),
    rejectRoleRequest: (id: string, role: string, reason: string) =>
      request('POST', `/users/${encodeURIComponent(id)}/role-requests/${encodeURIComponent(role)}/reject`, { reason }),
    sendPasswordReset: (id: string) => request('POST', `/users/${encodeURIComponent(id)}/password-reset`),
    forgotPassword: (email: string) => request('POST', '/auth/forgot-password', { email }),
    resendVerification: () => request('POST', '/auth/resend-verification'),
    resetPassword: (email: string, token: string, newPassword: string) =>
      request('POST', '/auth/reset-password', { email, token, newPassword }),

    listChildren: () => request<Child[]>('GET', '/family/children'),
    getChild: (id: string) => request<Child>('GET', `/family/children/${encodeURIComponent(id)}`),
    addChild: (req: ChildRequest) => request<Child>('POST', '/family/children', req),
    updateChild: (id: string, req: ChildRequest) => request<Child>('PUT', `/family/children/${encodeURIComponent(id)}`, req),
    removeChild: (id: string) => request('DELETE', `/family/children/${encodeURIComponent(id)}`),
    getDashboard: () => request<Dashboard>('GET', '/family/dashboard'),
    getGroups: () => request<FamilyGroups>('GET', '/family/groups'),

    browseCommunities: (query: CommunityQuery) => request<CommunityPage>('GET', `/communities${queryString(query)}`),
    myCommunities: async () => (await request<{ items: Community[] }>('GET', '/communities/mine')).items,
    suggestedCommunities: async () => (await request<{ items: Community[] }>('GET', '/communities/suggested')).items,
    getCommunity: (id: string) => request<Community>('GET', `/communities/${encodeURIComponent(id)}`),
    joinCommunity: (id: string) => request<Community>('POST', `/communities/${encodeURIComponent(id)}/join`),
    leaveCommunity: (id: string) => request<Community>('POST', `/communities/${encodeURIComponent(id)}/leave`),

    postFeed: (communityId: string, cursor?: string | null) =>
      request<PostPage>('GET', `/communities/${encodeURIComponent(communityId)}/posts${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`),
    getPost: (id: string) => request<Post>('GET', `/posts/${encodeURIComponent(id)}`),
    createPost: (communityId: string, req: PostRequest) =>
      request<Post>('POST', `/communities/${encodeURIComponent(communityId)}/posts`, req),
    editPost: (id: string, req: PostRequest) => request<Post>('PUT', `/posts/${encodeURIComponent(id)}`, req),
    deletePost: (id: string) => request('DELETE', `/posts/${encodeURIComponent(id)}`),
    reportPost: (id: string, reason: ReportReason, note?: string) =>
      request('POST', `/posts/${encodeURIComponent(id)}/report`, { reason, note }),
    blockAuthor: (postId: string) => request('POST', `/posts/${encodeURIComponent(postId)}/block-author`),
    comments: (postId: string, cursor?: string | null) =>
      request<CommentPage>('GET', `/posts/${encodeURIComponent(postId)}/comments${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`),
    addComment: (postId: string, req: PostRequest) =>
      request<Comment>('POST', `/posts/${encodeURIComponent(postId)}/comments`, req),
    editComment: (id: string, req: PostRequest) => request<Comment>('PUT', `/comments/${encodeURIComponent(id)}`, req),
    deleteComment: (id: string) => request('DELETE', `/comments/${encodeURIComponent(id)}`),
    likePost: (id: string) => request<PostLike>('PUT', `/posts/${encodeURIComponent(id)}/like`),
    unlikePost: (id: string) => request<PostLike>('DELETE', `/posts/${encodeURIComponent(id)}/like`),
    likeComment: (id: string) => request<CommentLike>('PUT', `/comments/${encodeURIComponent(id)}/like`),
    unlikeComment: (id: string) => request<CommentLike>('DELETE', `/comments/${encodeURIComponent(id)}/like`),
    reportComment: (id: string, reason: ReportReason, note?: string) =>
      request('POST', `/comments/${encodeURIComponent(id)}/report`, { reason, note }),
    blockCommentAuthor: (commentId: string) => request('POST', `/comments/${encodeURIComponent(commentId)}/block-author`),
    houseRules: () => request<HouseRules>('GET', '/house-rules'),
    acceptHouseRules: (version: number) => request<HouseRules>('POST', '/house-rules/accept', { version }),

    reviewQueue: (cursor?: string | null) =>
      request<ReviewQueue>('GET', `/moderation/posts${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`),
    approvePost: (id: string, submittedAt: string) =>
      request<ReviewDecision>('POST', `/moderation/posts/${encodeURIComponent(id)}/approve`, { submittedAt }),
    rejectPost: (id: string, submittedAt: string, reason?: string) =>
      request<ReviewDecision>('POST', `/moderation/posts/${encodeURIComponent(id)}/reject`, { submittedAt, reason }),
    commentReviewQueue: (cursor?: string | null) =>
      request<CommentReviewQueue>('GET', `/moderation/comments${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`),
    approveComment: (id: string, submittedAt: string) =>
      request<CommentReviewDecision>('POST', `/moderation/comments/${encodeURIComponent(id)}/approve`, { submittedAt }),
    rejectComment: (id: string, submittedAt: string, reason?: string) =>
      request<CommentReviewDecision>('POST', `/moderation/comments/${encodeURIComponent(id)}/reject`, { submittedAt, reason }),
    uploadImage: (file: File, onProgress?: (sent: number, total: number) => void, signal?: AbortSignal) =>
      sendImage<PostImage>(`${baseUrl.replace(/\/+$/, '')}/api/v1/images`, file, onProgress, signal),
    publishTeamPost: (communityId: string, body: string) =>
      request<Post>('POST', `/admin/communities/${encodeURIComponent(communityId)}/team-posts`, { body }),

    startUpload: (req: StartUploadRequest) => request<VideoUploadStart>('POST', '/videos/uploads', req),
    finishUpload: (id: string) => request<Video>('POST', `/videos/${encodeURIComponent(id)}/uploaded`),
    getVideo: (id: string) => request<Video>('GET', `/videos/${encodeURIComponent(id)}`),
    deleteVideo: (id: string) => request('DELETE', `/videos/${encodeURIComponent(id)}`),
  }
}

// One JSON request to /api/v1 with the auth cookie; a failed response becomes ApiError. Shared by every client.
export function createRequest(baseUrl: string, fetchFn: typeof fetch = (...args) => fetch(...args)) {
  const root = `${baseUrl.replace(/\/+$/, '')}/api/v1`
  return async function request<T = void>(method: string, path: string, body?: unknown): Promise<T> {
    const res = await fetchFn(`${root}${path}`, {
      method,
      credentials: 'include',
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
    if (!res.ok) throw await toApiError(res)
    const text = await res.text()
    return (text ? JSON.parse(text) : undefined) as T
  }
}

// "?q=sleep&kind=topic", leaving out empty values; "" when there are none.
function userQueryString(query: UserQuery): string {
  const params = new URLSearchParams()
  if (query.page) params.set('page', String(query.page))
  if (query.pageSize) params.set('pageSize', String(query.pageSize))
  if (query.q?.trim()) params.set('q', query.q.trim())
  if (query.status) params.set('status', query.status)
  if (query.requests) params.set('requests', query.requests)
  const s = params.toString()
  return s ? `?${s}` : ''
}

function queryString(query: CommunityQuery): string {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query))
    if (value !== undefined && value !== null && value !== '') params.set(key, String(value))
  const s = params.toString()
  return s ? `?${s}` : ''
}

interface Problem {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
  [extra: string]: unknown
}

async function toApiError(res: Response): Promise<ApiError> {
  let problem: Problem = {}
  if (res.headers.get('content-type')?.includes('json')) {
    try {
      problem = (await res.json()) as Problem
    } catch {
      // keep the empty problem
    }
  }
  const { title, detail, errors, type: _type, status: _status, instance: _instance, traceId: _traceId, ...extras } = problem
  return new ApiError(res.status, title ?? `http_${res.status}`, detail, errors ?? {}, extras)
}
