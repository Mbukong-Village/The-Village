import type { AuthApi } from './authApi'
import type { FamilyApi } from './familyApi'
import {
  ApiError, type Child, type ChildRequest, type Dashboard, type FamilyGroups, type Me, type RegisterRequest,
  type RegisterResult,  type UpdateProfileRequest,
} from './types'

/*
 * The one place the web app talks to the API (/api/v1, see SPEC.md).
 * Requests carry the HttpOnly auth cookie (credentials: 'include'); login asks for a cookie
 * session with ?useCookies=true. Failed responses become ApiError, using the API's
 * problem+json title (e.g. invalid_credentials) and validation errors when present.
 */
export function createApiClient(
  baseUrl: string, fetchFn: typeof fetch = (...args) => fetch(...args),
): AuthApi & FamilyApi {
  const root = `${baseUrl.replace(/\/+$/, '')}/api/v1`

  async function request<T = void>(method: string, path: string, body?: unknown): Promise<T> {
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
    forgotPassword: (email: string) => request('POST', '/auth/forgot-password', { email }),
    resetPassword: (email: string, token: string, newPassword: string) =>
      request('POST', '/auth/reset-password', { email, token, newPassword }),

    listChildren: () => request<Child[]>('GET', '/family/children'),
    getChild: (id: string) => request<Child>('GET', `/family/children/${encodeURIComponent(id)}`),
    addChild: (req: ChildRequest) => request<Child>('POST', '/family/children', req),
    updateChild: (id: string, req: ChildRequest) => request<Child>('PUT', `/family/children/${encodeURIComponent(id)}`, req),
    removeChild: (id: string) => request('DELETE', `/family/children/${encodeURIComponent(id)}`),
    getDashboard: () => request<Dashboard>('GET', '/family/dashboard'),
    getGroups: () => request<FamilyGroups>('GET', '/family/groups'),
  }
}

interface Problem {
  title?: string
  detail?: string
  errors?: Record<string, string[]>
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
  return new ApiError(res.status, problem.title ?? `http_${res.status}`, problem.detail, problem.errors ?? {})
}
