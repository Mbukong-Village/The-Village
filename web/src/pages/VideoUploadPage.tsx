import { useEffect, useRef, useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router'
import { ApiError, type Community, type Video } from '@village/client/api/types'
import { communityApi } from '../api/communityApi'
import { videoApi } from '../api/videoApi'
import { UploadError } from '@village/client/api/uploadFile'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { cleanText, textLength } from '@village/client/lib/postRules'
import { counterText } from '@village/client/lib/postText'
import {
  VIDEO_ACCEPT, VIDEO_DESCRIPTION_MAX, VIDEO_MAX_MINUTES, VIDEO_TITLE_MAX, canUploadVideos, checkVideoFile, videoContentType,
} from '@village/client/lib/videoRules'
import { SIZE_TEXT, TYPES_TEXT, announcedPercent, failureText, fileProblemText, videoError } from '@village/client/lib/videoText'
import { StaffOnly } from './ModerationPage'
import { Skeleton } from '../components/Skeleton'
import { friendlyError } from '@village/client/lib/errors'
import { useLoad } from '../lib/useLoad'

/** How often the page asks whether processing has finished. */
const POLL_MS = import.meta.env.MODE === 'test' ? 20 : 5000

type Stage =
  | { name: 'form' }
  | { name: 'uploading'; percent: number }
  | { name: 'processing'; video: Video }
  | { name: 'done'; video: Video }
  | { name: 'failed'; message: string }

type FieldErrors = Partial<Record<'community' | 'file' | 'title' | 'description' | 'rights', string>>

// /videos/upload (SPEC.md Sprint 5, stories 43–45): the file goes straight from the browser to the
// video service with a one-time address; then the page follows the video until it waits for review.
// Every video is shared in one community the uploader has joined (?community= picks it).
export function VideoUploadPage() {
  const { user } = useAuth()
  if (user && !canUploadVideos(user)) return <StaffOnly title="Upload a video" text="Only members of The Village's communities can upload videos." />
  return (
    <main className="dashboard">
      <header className="dashboard-header"><h1>Upload a video</h1></header>
      <UploadPanel />
    </main>
  )
}

function UploadPanel() {
  const joined = useLoad('mine', () => communityApi.myCommunities())
  if (joined.loading) return <section className="panel" aria-busy="true"><Skeleton lines={4} /></section>
  if (joined.error) {
    return (
      <section className="panel">
        <Alert kind="error">{friendlyError(joined.error)}</Alert>
        <div className="panel-actions"><Button type="button" variant="secondary" onClick={joined.retry}>Try again</Button></div>
      </section>
    )
  }
  if (!joined.data!.length) {
    return (
      <section className="panel" aria-labelledby="upload-form-heading">
        <h2 id="upload-form-heading">Join a community first</h2>
        <p>Every video is shared in a community. Join one, then come back to upload.</p>
        <div className="panel-actions"><Link to="/communities?tab=discover" className="btn btn-primary">Discover communities</Link></div>
      </section>
    )
  }
  return <UploadForm communities={joined.data!} />
}

function UploadForm({ communities }: { communities: Community[] }) {
  const [params] = useSearchParams()
  const asked = params.get('community')
  const [communityId, setCommunityId] = useState(() =>
    communities.find((c) => c.id === asked)?.id ?? (communities.length === 1 ? communities[0].id : ''))
  const [stage, setStage] = useState<Stage>({ name: 'form' })
  const [file, setFile] = useState<File>()
  const [title, setTitle] = useState('')
  const [description, setDescription] = useState('')
  const [rights, setRights] = useState(false)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [formError, setFormError] = useState<string>()
  const [confirmDetails, setConfirmDetails] = useState(false)
  const [busy, setBusy] = useState(false)
  const abort = useRef<AbortController | undefined>(undefined)
  const fileInput = useRef<HTMLInputElement>(null)
  const heading = useRef<HTMLHeadingElement>(null)

  // Leaving the page stops an upload in progress.
  useEffect(() => () => abort.current?.abort(), [])

  // While processing, ask every POLL_MS whether it has finished.
  const processingId = stage.name === 'processing' ? stage.video.id : undefined
  useEffect(() => {
    if (!processingId) return
    let current = true
    const timer = setInterval(() => {
      videoApi.getVideo(processingId).then((video) => {
        if (!current || video.status === 'processing' || video.status === 'uploaded' || video.status === 'awaitingUpload') return
        setStage(video.status === 'failed' ? { name: 'failed', message: failureText(video.failureCode) } : { name: 'done', video })
      }, () => { /* a missed check is retried at the next tick */ })
    }, POLL_MS)
    return () => { current = false; clearInterval(timer) }
  }, [processingId])

  // Each new stage is announced by moving focus to its heading.
  useEffect(() => { if (stage.name !== 'form') heading.current?.focus() }, [stage.name])

  function validate(): FieldErrors {
    const e: FieldErrors = {}
    if (!communityId) e.community = 'Choose the community to share your video in.'
    if (!file) e.file = `Choose a video (${TYPES_TEXT}, up to ${SIZE_TEXT}).`
    else if (checkVideoFile(file)) e.file = fileProblemText(checkVideoFile(file)!)
    const titleLength = textLength(cleanText(title))
    if (titleLength === 0) e.title = 'Give your video a title.'
    else if (titleLength > VIDEO_TITLE_MAX) e.title = `Keep the title to ${VIDEO_TITLE_MAX} characters or fewer.`
    if (textLength(cleanText(description)) > VIDEO_DESCRIPTION_MAX) e.description = 'Keep the description to 1,000 characters or fewer.'
    if (!rights) e.rights = 'Confirm that you have the right to share this video.'
    return e
  }

  async function submit(confirmed: boolean) {
    setFormError(undefined)
    const found = validate()
    setErrors(found)
    const first = (['community', 'file', 'title', 'description', 'rights'] as const).find((k) => found[k])
    if (first) return document.getElementById(`video-${first}`)?.focus()

    setBusy(true)
    let videoId: string | undefined
    try {
      const start = await videoApi.startUpload({
        communityId, title, description: description || undefined, fileName: file!.name, contentType: videoContentType(file!)!,
        sizeBytes: file!.size, confirmedRights: rights, confirmed,
      })
      videoId = start.video.id
      setConfirmDetails(false)
      abort.current = new AbortController()
      setStage({ name: 'uploading', percent: 0 })
      await videoApi.sendFile(start, file!, (sent, total) =>
        setStage({ name: 'uploading', percent: total > 0 ? Math.min(100, Math.floor((sent / total) * 100)) : 0 }), abort.current.signal)
      const video = await videoApi.finishUpload(videoId)
      setStage(video.status === 'failed' ? { name: 'failed', message: failureText(video.failureCode) }
        : video.status === 'processing' || video.status === 'uploaded' ? { name: 'processing', video } : { name: 'done', video })
    } catch (err) {
      // A started video that never got its file is removed, so it doesn't sit in "My videos".
      if (videoId && err instanceof UploadError) void videoApi.deleteVideo(videoId).catch(() => {})
      if (err instanceof ApiError && err.title === 'PersonalDetailsWarning') setConfirmDetails(true)
      if (err instanceof UploadError && err.kind === 'cancelled') {
        setStage({ name: 'form' })
        setFormError('Upload cancelled. Your details are still here when you want to try again.')
      } else if (videoId) {
        setStage({ name: 'failed', message: videoError(err) })
      } else {
        setStage({ name: 'form' })
        setFormError(videoError(err))
      }
    } finally {
      abort.current = undefined
      setBusy(false)
    }
  }

  function startAgain(keepDetails: boolean) {
    setStage({ name: 'form' })
    setFormError(undefined)
    setFile(undefined)
    if (fileInput.current) fileInput.current.value = ''
    if (!keepDetails) {
      setTitle('')
      setDescription('')
      setRights(false)
    }
  }

  if (stage.name === 'uploading') {
    return (
      <section className="panel" aria-labelledby="upload-stage">
        <h2 id="upload-stage" ref={heading} tabIndex={-1}>Uploading your video</h2>
        <progress className="upload-progress" max={100} value={stage.percent} aria-labelledby="upload-stage" />
        <p aria-hidden="true">Uploading… {stage.percent}%</p>
        <p className="visually-hidden" aria-live="polite">{announcedPercent(stage.percent)}% uploaded</p>
        <p className="muted">Keep this page open until the upload finishes.</p>
        <div className="panel-actions">
          <Button type="button" variant="secondary" onClick={() => abort.current?.abort()}>Cancel upload</Button>
        </div>
      </section>
    )
  }
  if (stage.name === 'processing') {
    return (
      <section className="panel" aria-labelledby="upload-stage">
        <h2 id="upload-stage" ref={heading} tabIndex={-1}>Processing your video</h2>
        <p role="status">Processing your video. This can take a few minutes.</p>
        <p className="muted">You can leave this page; we'll keep working on it.</p>
      </section>
    )
  }
  if (stage.name === 'done') {
    return (
      <section className="panel" aria-labelledby="upload-stage">
        <h2 id="upload-stage" ref={heading} tabIndex={-1}>Uploaded</h2>
        {stage.video.thumbnailUrl && <img className="video-thumbnail" src={stage.video.thumbnailUrl} alt="" />}
        <p className="video-title">{stage.video.title}</p>
        <p role="status">Waiting for a moderator. Only you can see it.</p>
        <div className="panel-actions">
          <Button type="button" variant="secondary" onClick={() => startAgain(false)}>Upload another video</Button>
        </div>
      </section>
    )
  }
  if (stage.name === 'failed') {
    return (
      <section className="panel" aria-labelledby="upload-stage">
        <h2 id="upload-stage" ref={heading} tabIndex={-1}>Your video couldn't be uploaded</h2>
        <Alert kind="error">{stage.message}</Alert>
        <div className="panel-actions">
          <Button type="button" onClick={() => startAgain(true)}>Try again</Button>
        </div>
      </section>
    )
  }

  const titleLength = textLength(cleanText(title))
  const descriptionLength = textLength(cleanText(description))
  return (
    <section className="panel" aria-labelledby="upload-form-heading">
      <h2 id="upload-form-heading">Share a video with parents</h2>
      <p className="muted">
        {TYPES_TEXT}, up to {SIZE_TEXT} and {VIDEO_MAX_MINUTES} minutes. A moderator checks every video before parents see it.
      </p>
      <form onSubmit={(e: FormEvent) => { e.preventDefault(); void submit(false) }} noValidate>
        {formError && <Alert kind="error">{formError}</Alert>}
        {confirmDetails && (
          <div className="panel-actions">
            <Button type="button" busy={busy} busyText="Starting…" onClick={() => void submit(true)}>
              Upload anyway
            </Button>
          </div>
        )}
        <div className="field">
          <label htmlFor="video-community">Community</label>
          <select id="video-community" value={communityId} onChange={(e) => setCommunityId(e.target.value)} disabled={busy}
            aria-invalid={errors.community ? true : undefined} aria-describedby={errors.community ? 'video-community-error' : undefined}>
            <option value="">Choose a community</option>
            {communities.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
          {errors.community && <p id="video-community-error" className="field-error">{errors.community}</p>}
        </div>
        <div className="field">
          <label htmlFor="video-file">Video file</label>
          <input id="video-file" ref={fileInput} type="file" accept={VIDEO_ACCEPT} disabled={busy}
            aria-invalid={errors.file ? true : undefined} aria-describedby={errors.file ? 'video-file-error' : undefined}
            onChange={(e) => {
              const chosen = e.target.files?.[0]
              setFile(chosen)
              setErrors((prev) => ({ ...prev, file: chosen && checkVideoFile(chosen) ? fileProblemText(checkVideoFile(chosen)!) : undefined }))
            }} />
          {errors.file && <p id="video-file-error" className="field-error">{errors.file}</p>}
        </div>
        <div className="field">
          <label htmlFor="video-title">Title</label>
          <input id="video-title" value={title} onChange={(e) => setTitle(e.target.value)} disabled={busy}
            aria-invalid={errors.title ? true : undefined} aria-describedby={`video-title-count${errors.title ? ' video-title-error' : ''}`} />
          <p id="video-title-count" className="muted">{counterText(titleLength, VIDEO_TITLE_MAX)}</p>
          {errors.title && <p id="video-title-error" className="field-error">{errors.title}</p>}
        </div>
        <div className="field">
          <label htmlFor="video-description">Description (optional)</label>
          <textarea id="video-description" rows={4} value={description} onChange={(e) => setDescription(e.target.value)} disabled={busy}
            aria-invalid={errors.description ? true : undefined}
            aria-describedby={`video-description-count${errors.description ? ' video-description-error' : ''}`} />
          <p id="video-description-count" className="muted">{counterText(descriptionLength, VIDEO_DESCRIPTION_MAX)}</p>
          {errors.description && <p id="video-description-error" className="field-error">{errors.description}</p>}
        </div>
        <div className="field">
          <label className="check">
            <input id="video-rights" type="checkbox" checked={rights} onChange={(e) => setRights(e.target.checked)} disabled={busy}
              aria-invalid={errors.rights ? true : undefined} aria-describedby={errors.rights ? 'video-rights-error' : undefined} />
            I made this video or have the right to share it, and it doesn't show other people's children.
          </label>
          {errors.rights && <p id="video-rights-error" className="field-error">{errors.rights}</p>}
        </div>
        <Button busy={busy} busyText="Starting…">Upload video</Button>
      </form>
    </section>
  )
}
