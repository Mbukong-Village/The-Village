import type { Post } from '@village/client/api/types'

// The labels beside a post's author: the team badge, and the writer's own review status.
export function PostLabels({ post }: { post: Post }) {
  return (
    <>
      {post.isTeam && <span className="post-team">Team</span>}
      {post.isPending && <span className="post-pending">Awaiting review</span>}
      {post.isRejected && <span className="post-pending post-rejected">Not approved</span>}
    </>
  )
}

// Under the text, for the writer only (nobody else is ever sent a pending or rejected post).
export function PostStatusNote({ post }: { post: Post }) {
  if (post.isPending) return <p className="post-pending-note">Only you can see this until a moderator has checked it{post.images.length ? ', pictures included' : ''}.</p>
  if (!post.isRejected) return null
  return (
    <div className="post-pending-note">
      <p>A moderator didn't approve this post, so only you can see it. Edit it to send it for review again.</p>
      {post.rejectionReason && <p>Reason: {post.rejectionReason}</p>}
    </div>
  )
}
