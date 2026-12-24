import { useId, type Ref } from 'react'
import { Link } from 'react-router'
import type { Post } from '@village/client/api/types'
import { actionsFor, commentCountText, likeCountText, postPath, timeAgo } from '@village/client/lib/postText'
import { ActionsMenu, type ContentAction } from './ActionsMenu'
import { PostImages } from './PostImages'
import { PostLabels, PostStatusNote } from './PostStatus'

export type PostAction = ContentAction


interface Props {
  post: Post
  onAction: (action: PostAction, post: Post) => void
  /** Lets the feed move focus here, e.g. to the first post of a newly loaded page. */
  ref?: Ref<HTMLElement>
}

// One post in the feed: who wrote it (display name only), when, the plain text, its counts (the comment
// count opens the post's page) and an actions menu.
export function PostCard({ post, onAction, ref }: Props) {
  const headingId = useId()
  const edited = post.editedAt !== null
  return (
    <article ref={ref} tabIndex={-1} className="post-card" aria-labelledby={headingId}>
      <header className="post-meta">
        <h3 id={headingId} className="post-author">{post.author.displayName}</h3>
        <span className="muted">
          <time dateTime={post.createdAt} title={new Date(post.createdAt).toLocaleString()}>{timeAgo(post.createdAt)}</time>
          {edited && <> · Edited</>}
        </span>
        <PostLabels post={post} />
        <ActionsMenu label={`More actions for ${post.author.displayName}'s post`}
          items={actionsFor(post.isMine, 'post', post.author.displayName, !post.isTeam && !post.isFormerMember)} onSelect={(a) => onAction(a, post)} />
      </header>
      {/* Plain text only: React escapes it, and white-space keeps the writer's line breaks. */}
      {post.body && <p className="post-body">{post.body}</p>}
      <PostImages images={post.images} owner={`${post.author.displayName}'s post`} />
      <PostStatusNote post={post} />
      <footer className="post-counts muted">
        <span>{likeCountText(post.likeCount)}</span>
        <Link to={postPath(post)} className="post-open"
          aria-label={`${commentCountText(post.commentCount)} on ${post.author.displayName}'s post`}>
          {commentCountText(post.commentCount)}
        </Link>
      </footer>
    </article>
  )
}
