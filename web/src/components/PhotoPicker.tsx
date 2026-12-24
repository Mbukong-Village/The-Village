import { useEffect, useId, useRef, type Dispatch, type SetStateAction } from 'react'
import { postApi } from '../api/postApi'
import { ApiError } from '@village/client/api/types'
import { CHILD_DECLARATION, IMAGE_ACCEPT, imageFileProblem } from '@village/client/lib/imageRules'
import { postError } from '@village/client/lib/postText'

import type { Photo } from '../lib/photos'

/*
 * "Add photos" for a post or comment being written: each chosen picture uploads at once (with a
 * progress bar and Remove, which also cancels), and the writer ticks the declaration that any child shown
 * is their own or they have permission. The server removes hidden details such as location.
 */
const RULES_CODES = new Set(['HouseRulesNotAccepted', 'HouseRulesOutdated'])

export function PhotoPicker({ photos, setPhotos, max, declared, setDeclared, declarationError, disabled, onNeedsRules }: {
  photos: Photo[]
  setPhotos: Dispatch<SetStateAction<Photo[]>>
  max: number
  declared: boolean
  setDeclared: (declared: boolean) => void
  declarationError?: string
  disabled?: boolean
  /** The house rules must be agreed to first: show them, and call retry once they are. */
  onNeedsRules?: (retry: () => void) => void
}) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  const room = max - photos.length
  const noun = max === 1 ? 'photo' : 'photos'

  // Leaving the page stops uploads in progress.
  const live = useRef(photos)
  useEffect(() => { live.current = photos })
  useEffect(() => () => { for (const p of live.current) p.controller.abort() }, [])

  function update(key: string, change: Partial<Photo>) {
    setPhotos((list) => list.map((p) => (p.key === key ? { ...p, ...change } : p)))
  }

  async function upload(photo: Photo, file: File) {
    try {
      const image = await postApi.uploadImage(file,
        (sent, total) => update(photo.key, { percent: total ? Math.round((sent / total) * 100) : 0 }), photo.controller.signal)
      update(photo.key, { image, percent: 100 })
    } catch (err) {
      if (err instanceof ApiError && err.title === 'cancelled') return
      // Not yet agreed to the (new) house rules: the photo waits while they're shown, then uploads.
      if (err instanceof ApiError && RULES_CODES.has(err.title) && onNeedsRules) {
        onNeedsRules(() => void upload(photo, file))
        return
      }
      update(photo.key, { error: postError(err) })
    }
  }

  function choose(files: FileList | null) {
    if (!files) return
    const chosen = [...files]
    const added: Photo[] = []
    for (const file of chosen.slice(0, Math.max(room, 0))) {
      const problem = imageFileProblem(file)
      const photo: Photo = { key: crypto.randomUUID(), name: file.name, percent: 0, controller: new AbortController(),
        error: problem ? postError(new ApiError(400, problem)) : undefined }
      added.push(photo)
      if (!problem) void upload(photo, file)
    }
    if (chosen.length > room) {
      added.push({ key: crypto.randomUUID(), name: '', percent: 0, controller: new AbortController(),
        error: `You can add up to ${max} ${noun}. The rest weren't added.` })
    }
    setPhotos((list) => [...list, ...added])
    if (input.current) input.current.value = ''
  }

  function remove(photo: Photo) {
    photo.controller.abort()
    setPhotos((list) => list.filter((p) => p.key !== photo.key))
  }

  return (
    <div className="photo-picker">
      {photos.length > 0 && (
        <ul className="photo-list" aria-label={`Chosen ${noun}`}>
          {photos.map((photo) => {
            const label = photo.name
            return (
              <li key={photo.key} className={photo.error ? 'photo-item photo-failed' : 'photo-item'}>
                {photo.image
                  ? <img src={photo.image.thumbnailUrl} alt={`Preview of ${label}`} className="photo-preview" />
                  : !photo.error && <progress className="upload-progress" max={100} value={photo.percent} aria-label={`Uploading ${label}`} />}
                <span className="photo-name">{photo.error ? <span className="field-error">{label ? `${label}: ` : ''}{photo.error}</span> : label}</span>
                <button type="button" className="btn btn-secondary btn-small" onClick={() => remove(photo)} disabled={disabled}
                  aria-label={label ? `Remove ${label}` : `Dismiss: ${photo.error}`}>{label ? 'Remove' : 'OK'}</button>
              </li>
            )
          })}
        </ul>
      )}
      <input ref={input} id={`${id}-file`} type="file" accept={IMAGE_ACCEPT} multiple={max > 1} className="visually-hidden"
        tabIndex={-1} aria-hidden="true" onChange={(e) => choose(e.target.files)} />
      {room > 0 && (
        <button type="button" className="btn btn-secondary" onClick={() => input.current?.click()} disabled={disabled}>
          {max === 1 ? 'Add a photo' : photos.length ? 'Add more photos' : 'Add photos'}
        </button>
      )}
      {photos.some((p) => !p.error) && (
        <div className="field">
          <label className="checkbox">
            <input type="checkbox" checked={declared} onChange={(e) => setDeclared(e.target.checked)} disabled={disabled}
              aria-invalid={declarationError ? true : undefined} aria-describedby={declarationError ? `${id}-declaration-error` : `${id}-review`} />
            {CHILD_DECLARATION}
          </label>
          {declarationError && <p id={`${id}-declaration-error`} className="field-error">{declarationError}</p>}
          <p id={`${id}-review`} className="muted">
            A moderator checks every picture before anyone else sees it. Location and other hidden details are removed.
          </p>
        </div>
      )}
    </div>
  )
}
