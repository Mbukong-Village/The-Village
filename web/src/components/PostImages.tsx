import { useEffect, useRef, useState } from 'react'
import type { PostImage } from '@village/client/api/types'

/*
 * The pictures in a post or comment: thumbnails in a grid; tapping one opens it full size. Writers can't
 * add a description yet, so each picture is named by its place ("Picture 2 of 3 in Sam's post").
 * A link that has expired (they last about 15 minutes) shows a note to reload instead of a broken image.
 */
export function PostImages({ images, owner }: { images: PostImage[]; owner: string }) {
  const [open, setOpen] = useState<number>()
  if (images.length === 0) return null
  const name = (i: number) => images.length === 1 ? `Picture in ${owner}` : `Picture ${i + 1} of ${images.length} in ${owner}`
  return (
    <>
      <ul className={`post-images post-images-${Math.min(images.length, 4)}`} aria-label={`Pictures in ${owner}`}>
        {images.map((image, i) => (
          <li key={image.id}>
            <button type="button" className="post-image-button" onClick={() => setOpen(i)} aria-label={`${name(i)}: open full size`}>
              <Picture src={image.thumbnailUrl} alt="" width={image.width} height={image.height} />
            </button>
          </li>
        ))}
      </ul>
      {open !== undefined && (
        <ImageViewer images={images} index={open} name={name} onIndex={setOpen} onClose={() => setOpen(undefined)} />
      )}
    </>
  )
}

function Picture({ src, alt, width, height, className }: { src: string; alt: string; width: number; height: number; className?: string }) {
  const [failed, setFailed] = useState(false)
  if (failed) return <span className="post-image-missing">This picture can't be shown right now. Reload the page to try again.</span>
  return <img src={src} alt={alt} width={width} height={height} className={className} loading="lazy" decoding="async" onError={() => setFailed(true)} />
}

// Full size, one at a time. Focus starts on Close and stays inside; Escape closes; arrow keys move.
function ImageViewer({ images, index, name, onIndex, onClose }: {
  images: PostImage[]
  index: number
  name: (i: number) => string
  onIndex: (i: number) => void
  onClose: () => void
}) {
  const close = useRef<HTMLButtonElement>(null)
  const dialog = useRef<HTMLDivElement>(null)
  const image = images[index]
  const many = images.length > 1

  useEffect(() => {
    const opener = document.activeElement as HTMLElement | null
    close.current?.focus()
    return () => opener?.focus()
  }, [])

  function onKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); onClose() }
    else if (many && e.key === 'ArrowRight') onIndex((index + 1) % images.length)
    else if (many && e.key === 'ArrowLeft') onIndex((index - 1 + images.length) % images.length)
    else if (e.key === 'Tab') {
      const controls = [...(dialog.current?.querySelectorAll<HTMLElement>('button') ?? [])]
      const first = controls[0]
      const last = controls.at(-1)
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last?.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first?.focus() }
    }
  }

  return (
    <div className="overlay image-viewer-overlay" onKeyDown={onKeyDown} onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div ref={dialog} className="image-viewer" role="dialog" aria-modal="true" aria-label={name(index)}>
        <Picture key={image.id} src={image.url} alt={name(index)} width={image.width} height={image.height} className="image-viewer-picture" />
        <div className="image-viewer-actions">
          {many && <button type="button" className="btn btn-secondary" onClick={() => onIndex((index - 1 + images.length) % images.length)}>Previous</button>}
          {many && <span className="muted" aria-live="polite">{index + 1} of {images.length}</span>}
          {many && <button type="button" className="btn btn-secondary" onClick={() => onIndex((index + 1) % images.length)}>Next</button>}
          <button ref={close} type="button" className="btn btn-primary" onClick={onClose}>Close</button>
        </div>
      </div>
    </div>
  )
}
