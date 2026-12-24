import { useCallback, useId, useRef, useState } from 'react'
import { postApi } from '../api/postApi'
import { ApiError, type Comment, type HouseRules, type Post, type PostRequest } from '@village/client/api/types'
import { COMMENT_MAX, POST_MAX, cleanText, textLength, textProblem } from '@village/client/lib/postRules'
import { COMMENT_IMAGES_MAX, POST_IMAGES_MAX } from '@village/client/lib/imageRules'
import { counterText, personalDetailsText, postError } from '@village/client/lib/postText'
import { Alert } from './Alert'
import { Button } from './Button'
import { ConfirmDialog } from './ConfirmDialog'
import { PhotoPicker } from './PhotoPicker'
import { photoIds, photosReady, type Photo } from '../lib/photos'

// Text the server refused stays put, so nothing the writer typed is lost.
const FIELD_CODES = new Set(['BodyEmpty', 'BodyTooLong', 'ContentBlocked'])
const PHOTO_CODES = new Set(['TooManyImages', 'ImageNotAvailable'])

interface TextComposerProps<T extends { isPending: boolean }> {
  noun: 'post' | 'comment'
  label: string
  /** Names the form for screen readers; leave out when the label already does. */
  formLabel?: string
  placeholder?: string
  max: number
  initial?: string
  rows: number
  submitLabel: string
  busyLabel: string
  communityName: string
  /** Empties the box after saving (new posts and comments; not edits). */
  clearOnSave: boolean
  save: (request: PostRequest) => Promise<T>
  doneText: (saved: T) => string
  onSaved: (saved: T) => void
  onCancel?: () => void
  /** New posts and comments: how many photos can be added (0: none, as when editing). */
  maxImages?: number
  /** Editing something that has pictures: the text may be left empty. */
  hasImages?: boolean
}

/*
 * Write or edit a post or comment. Plain text, counted as the API counts it (after cleaning).
 * The API decides the rest; this asks the writer when it needs them to:
 * - personal details found → "Post anyway?" (sent again with confirmed: true);
 * - house rules not yet accepted (or changed) → the rules with "I agree", then sent again;
 * - flagged for review → saved, and the writer is told only they can see it for now.
 * With photos the text is optional, the declaration box must be ticked, and it always waits for review.
 */
export function TextComposer<T extends { isPending: boolean }>(props: TextComposerProps<T>) {
  const { noun, label, formLabel, placeholder, max, initial = '', rows, submitLabel, busyLabel, communityName,
    clearOnSave, save, doneText, onSaved, onCancel, maxImages = 0, hasImages = false } = props
  const id = useId()
  const box = useRef<HTMLTextAreaElement>(null)
  const [body, setBody] = useState(initial)
  const [fieldError, setFieldError] = useState<string>()
  const [formError, setFormError] = useState<string>()
  const [done, setDone] = useState<string>()
  const [busy, setBusy] = useState(false)
  const [details, setDetails] = useState<unknown>() // set: asking "Post anyway?"
  const [rules, setRules] = useState<HouseRules>() // set: asking to agree to the house rules
  const [agreeing, setAgreeing] = useState(false)
  const [photos, setPhotos] = useState<Photo[]>([])
  const [declared, setDeclared] = useState(false)
  const [declarationError, setDeclarationError] = useState<string>()
  // Photo uploads waiting for the house rules to be agreed to.
  const waitingForRules = useRef<(() => void)[]>([])
  const needsRules = useCallback((retry: () => void) => {
    waitingForRules.current.push(retry)
    postApi.houseRules().then(setRules, (e: unknown) => setFormError(`We couldn't load the house rules. ${postError(e)}`))
  }, [])

  const length = textLength(cleanText(body))
  const over = length > max

  async function send(confirmed = false) {
    setFieldError(undefined)
    setFormError(undefined)
    setDone(undefined)
    setDeclarationError(undefined)
    const withPictures = photos.length > 0 || hasImages
    const problem = textProblem(cleanText(body), max)
    if (problem && !(problem === 'BodyEmpty' && withPictures)) {
      setFieldError(postError(new ApiError(400, problem)))
      box.current?.focus()
      return
    }
    if (!photosReady(photos)) {
      setFormError(photos.some((p) => p.error)
        ? "Remove the photos that couldn't be added, then try again."
        : 'Wait for your photos to finish uploading.')
      return
    }
    if (photos.length > 0 && !declared) {
      setDeclarationError(postError(new ApiError(400, 'ImagesNotDeclared')))
      return
    }
    setBusy(true)
    try {
      const saved = await save(photos.length > 0
        ? { body, confirmed, imageIds: photoIds(photos), childDeclaration: declared }
        : { body, confirmed })
      setDetails(undefined)
      if (clearOnSave) {
        setBody('')
        setPhotos([])
        setDeclared(false)
      }
      setDone(doneText(saved))
      onSaved(saved)
    } catch (err) {
      setDetails(undefined)
      await refused(err)
    } finally {
      setBusy(false)
    }
  }

  async function refused(err: unknown) {
    const code = err instanceof ApiError ? err.title : undefined
    if (code === 'PersonalDetailsWarning' && err instanceof ApiError) {
      setDetails(err.extras.personalDetails ?? [])
    } else if (code === 'HouseRulesNotAccepted' || code === 'HouseRulesOutdated') {
      try {
        setRules(await postApi.houseRules())
      } catch (e) {
        setFormError(`We couldn't load the house rules. ${postError(e)}`)
      }
    } else if (code === 'ImagesNotDeclared') {
      setDeclarationError(postError(err))
    } else if (code && PHOTO_CODES.has(code)) {
      setFormError(postError(err))
    } else if (code && FIELD_CODES.has(code)) {
      setFieldError(postError(err))
      box.current?.focus()
    } else {
      setFormError(`We couldn't ${submitLabel.toLowerCase()} that. ${postError(err)}`)
    }
  }

  async function agree() {
    if (!rules) return
    setAgreeing(true)
    try {
      await postApi.acceptHouseRules(rules.version)
      setRules(undefined)
      const retries = waitingForRules.current
      waitingForRules.current = []
      // Opened by a photo: finish its upload; the writer posts when they're ready.
      if (retries.length) retries.forEach((retry) => retry())
      else await send()
    } catch (err) {
      if (err instanceof ApiError && err.title === 'HouseRulesOutdated') {
        // They changed while the dialog was open: show the new ones.
        try { setRules(await postApi.houseRules()) } catch { setRules(undefined) }
      } else {
        setRules(undefined)
        setFormError(`We couldn't save your agreement. ${postError(err)}`)
      }
    } finally {
      setAgreeing(false)
    }
  }

  return (
    <form className="post-composer" noValidate aria-label={formLabel} onSubmit={(e) => { e.preventDefault(); void send() }}>
      <div className="field">
        <label htmlFor={`${id}-body`}>{label}</label>
        <textarea ref={box} id={`${id}-body`} name="body" rows={rows} value={body} placeholder={placeholder}
          aria-invalid={fieldError || over ? true : undefined}
          aria-describedby={`${id}-counter${fieldError ? ` ${id}-error` : ''}`}
          onChange={(e) => { setBody(e.target.value); setFieldError(undefined); setDone(undefined) }} />
        <div className="composer-under">
          {fieldError ? <p id={`${id}-error`} className="field-error">{fieldError}</p> : <span />}
          <span id={`${id}-counter`} className={over ? 'composer-counter over' : 'composer-counter'}>
            {counterText(length, max)}
          </span>
        </div>
      </div>
      <p className="muted">Plain text only: links show as text.</p>
      {maxImages > 0 && (
        <PhotoPicker photos={photos} setPhotos={setPhotos} max={maxImages} declared={declared}
          setDeclared={(d) => { setDeclared(d); setDeclarationError(undefined) }} declarationError={declarationError} disabled={busy}
          onNeedsRules={needsRules} />
      )}
      {formError && <Alert kind="error">{formError}</Alert>}
      {done && <Alert kind="success">{done}</Alert>}
      <div className="composer-actions">
        {onCancel && <button type="button" className="btn btn-secondary" onClick={onCancel} disabled={busy}>Cancel</button>}
        <Button busy={busy} busyText={busyLabel}>{submitLabel}</Button>
      </div>

      {details !== undefined && (
        <ConfirmDialog title="Share personal details?" confirmLabel={`${submitLabel} anyway`} busyLabel={busyLabel}
          cancelLabel="Go back and edit" confirmVariant="primary" busy={busy}
          onCancel={() => { setDetails(undefined); box.current?.focus() }} onConfirm={() => void send(true)}>
          <p>It looks like your {noun} includes {personalDetailsText(details)}. Everyone in {communityName} will be able to see it.</p>
          <p>Once people have read it, it can't be taken back.</p>
        </ConfirmDialog>
      )}

      {rules && (
        <ConfirmDialog title="House rules" confirmLabel="I agree" busyLabel="Saving…" cancelLabel="Not now"
          confirmVariant="primary" busy={agreeing} onConfirm={() => void agree()}
          onCancel={() => {
            setRules(undefined)
            if (waitingForRules.current.length) {
              waitingForRules.current = []
              setPhotos((list) => list.map((p) => (p.image || p.error ? p : { ...p, error: 'Agree to the house rules to add photos.' })))
            }
          }}>
          <p>Before you {noun === 'post' ? 'post' : 'comment'}, please read and agree to the house rules.</p>
          <div className="house-rules">{rules.text}</div>
        </ConfirmDialog>
      )}
    </form>
  )
}

const REVIEW = 'Until then, only you can see it.'

/** Write a post (up to 2000 characters, and up to 4 photos), or edit your own (text only). */
export function PostComposer({ communityId, communityName, editing, onSaved, onCancel }: {
  communityId: string
  communityName: string
  /** Editing this post (the writer's own); otherwise a new post. */
  editing?: Post
  onSaved: (post: Post) => void
  onCancel?: () => void
}) {
  return (
    <TextComposer<Post> noun="post" max={POST_MAX} communityName={communityName} onSaved={onSaved} onCancel={onCancel}
      label={editing ? 'Edit your post' : 'Write a post'}
      formLabel={editing ? undefined : `Write a post in ${communityName}`}
      placeholder={editing ? undefined : `Share something with ${communityName}`}
      initial={editing?.body} rows={editing ? 4 : 3} clearOnSave={!editing}
      maxImages={editing ? 0 : POST_IMAGES_MAX} hasImages={(editing?.images.length ?? 0) > 0}
      submitLabel={editing ? 'Save' : 'Post'} busyLabel={editing ? 'Saving…' : 'Posting…'}
      save={(r) => (editing ? postApi.editPost(editing.id, r) : postApi.createPost(communityId, r))}
      doneText={(p) => (p.isPending
        ? `Thanks. Your post is waiting for a moderator to check it. ${REVIEW}`
        : editing ? 'Your post was updated.' : `Your post is up in ${communityName}.`)} />
  )
}

/** Comment on a post (up to 1000 characters, and 1 photo), or edit your own comment (text only). */
export function CommentComposer({ postId, communityName, editing, onSaved, onCancel }: {
  postId: string
  communityName: string
  editing?: Comment
  onSaved: (comment: Comment) => void
  onCancel?: () => void
}) {
  return (
    <TextComposer<Comment> noun="comment" max={COMMENT_MAX} communityName={communityName} onSaved={onSaved} onCancel={onCancel}
      label={editing ? 'Edit your comment' : 'Write a comment'}
      initial={editing?.body} rows={editing ? 3 : 2} clearOnSave={!editing}
      maxImages={editing ? 0 : COMMENT_IMAGES_MAX} hasImages={(editing?.images.length ?? 0) > 0}
      submitLabel={editing ? 'Save' : 'Comment'} busyLabel={editing ? 'Saving…' : 'Sending…'}
      save={(r) => (editing ? postApi.editComment(editing.id, r) : postApi.addComment(postId, r))}
      doneText={(c) => (c.isPending
        ? `Thanks. Your comment is waiting for a moderator to check it. ${REVIEW}`
        : editing ? 'Your comment was updated.' : 'Your comment was added.')} />
  )
}
