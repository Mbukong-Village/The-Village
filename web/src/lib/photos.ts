import type { PostImage } from '@village/client/api/types'

/** A photo being added to a post or comment (components/PhotoPicker). */
export interface Photo {
  key: string
  name: string
  percent: number
  image?: PostImage // set once uploaded
  error?: string // set when it failed
  controller: AbortController
}

export const photosReady = (photos: Photo[]) => photos.every((p) => p.image)
export const photoIds = (photos: Photo[]) => photos.flatMap((p) => (p.image ? [p.image.id] : []))
