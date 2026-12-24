import type { Me } from '@village/client/api/types'

// Roles that may use communities (as the API's CommunityMember policy). A Mentor or Specialist
// waiting for approval has none of them yet.
const COMMUNITY_ROLES = ['Parent', 'Mentor', 'Specialist', 'Moderator', 'Admin']

export const canUseCommunities = (user: Me) => user.roles.some((r) => COMMUNITY_ROLES.includes(r))
