// Pictures in posts and comments: the same limits as the API (api/Api/Images/ImageRules.cs,
// ContentImage.MaxPerPost / MaxPerComment). The server checks the file's real content again.

export const IMAGE_TYPES = ['image/jpeg', 'image/png', 'image/webp'] as const
export const IMAGE_ACCEPT = IMAGE_TYPES.join(',')
export const IMAGE_MAX_BYTES = 10 * 1024 * 1024
export const POST_IMAGES_MAX = 4
export const COMMENT_IMAGES_MAX = 1

export type ImageFileProblem = 'TypeNotAllowed' | 'ImageEmpty' | 'ImageTooLarge'

/** Why a chosen file can't be uploaded, before sending it; undefined when it can. */
export function imageFileProblem(file: { type: string; size: number }): ImageFileProblem | undefined {
  if (!(IMAGE_TYPES as readonly string[]).includes(file.type)) return 'TypeNotAllowed'
  if (file.size === 0) return 'ImageEmpty'
  return file.size > IMAGE_MAX_BYTES ? 'ImageTooLarge' : undefined
}

export const CHILD_DECLARATION =
  "Any child in these pictures is my own, or I have their parent's permission to share them."
