import type { Me } from '@village/client/api/types'

// The team's roles, as the API's ModeratorOnly and AdminOnly policies.
export const canReview = (user: Me) => user.roles.includes('Moderator') || user.roles.includes('Admin')
export const isAdmin = (user: Me) => user.roles.includes('Admin')

/** Reasons are optional and shown only to the writer. */
export const REJECT_REASON_MAX = 500
