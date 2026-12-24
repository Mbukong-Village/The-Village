import type { Me } from '../api/types'

// The video upload rules (SPEC.md Sprint 5), the same as the API's VideoRules.

/** Allowed file name endings and the type each must be sent as. */
export const VIDEO_TYPES: Record<string, string> = {
  '.mp4': 'video/mp4',
  '.mov': 'video/quicktime',
  '.webm': 'video/webm',
}
export const VIDEO_ACCEPT = [...Object.keys(VIDEO_TYPES), ...Object.values(VIDEO_TYPES)].join(',')
export const VIDEO_MAX_BYTES = 200 * 1024 * 1024
export const VIDEO_MAX_MINUTES = 10
export const VIDEO_TITLE_MAX = 100
export const VIDEO_DESCRIPTION_MAX = 1000

/** Every community role, Parents included (the API's VideoRules.UploaderRoles). Every video is reviewed first. */
const UPLOADER_ROLES = ['Parent', 'Mentor', 'Specialist', 'Moderator', 'Admin']
export const canUploadVideos = (user: Me) => UPLOADER_ROLES.some((r) => user.roles.includes(r))

export type VideoFileProblem = 'type' | 'empty' | 'tooLarge'

/** The type to send for a file, or undefined if it isn't one we take. Browsers sometimes leave file.type empty. */
export function videoContentType(file: { name: string; type: string }): string | undefined {
  const dot = file.name.lastIndexOf('.')
  const expected = dot < 0 ? undefined : VIDEO_TYPES[file.name.slice(dot).toLowerCase()]
  if (!expected) return undefined
  return file.type === '' || file.type.toLowerCase() === expected ? expected : undefined
}

export function checkVideoFile(file: { name: string; type: string; size: number }): VideoFileProblem | undefined {
  if (!videoContentType(file)) return 'type'
  if (file.size <= 0) return 'empty'
  return file.size > VIDEO_MAX_BYTES ? 'tooLarge' : undefined
}
