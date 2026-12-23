import { likeCountText } from '@village/client/lib/postText'

// Like or unlike, with the count beside it. aria-pressed tells screen readers whether it's liked.
export function LikeButton({ liked, count, what, onToggle }: {
  liked: boolean
  count: number
  /** "Sam's post", "Priya's comment" */
  what: string
  onToggle: () => void
}) {
  return (
    <span className="like">
      <button type="button" className={liked ? 'like-button liked' : 'like-button'} aria-pressed={liked}
        aria-label={`Like ${what}`} onClick={onToggle}>
        <span aria-hidden="true">{liked ? '♥' : '♡'}</span> {liked ? 'Liked' : 'Like'}
      </button>
      <span className="muted">{likeCountText(count)}</span>
    </span>
  )
}
