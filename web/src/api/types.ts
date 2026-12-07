// Request and response shapes of the real API (/api/v1, see SPEC.md and api/Api/Endpoints/Contracts.cs).

export type SignUpRole = 'Parent' | 'Mentor' | 'Specialist'
export const signUpRoles: SignUpRole[] = ['Parent', 'Mentor', 'Specialist']

export interface RegisterRequest {
  email: string
  password: string
  dateOfBirth: string // yyyy-mm-dd
  role: SignUpRole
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
export class ApiError extends Error {
  readonly status: number
  readonly title: string
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, title: string, detail?: string, fieldErrors: Record<string, string[]> = {}) {
    super(detail ?? title)
    this.status = status
    this.title = title
    this.fieldErrors = fieldErrors
  }
}
