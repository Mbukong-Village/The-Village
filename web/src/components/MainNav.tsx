import { NavLink } from 'react-router'
import type { Me } from '@village/client/api/types'
import { canReview, isAdmin } from '../lib/staff'
import { canUploadVideos } from '@village/client/lib/videoRules'

// The signed-in links, shared by the site header and the full-screen video feed's bar.
export function MainNav({ user, className = 'site-nav' }: { user: Me; className?: string }) {
  return (
    <nav className={className} aria-label="Main">
      <NavLink to="/home" end>Home</NavLink>
      <NavLink to="/dashboard">Family</NavLink>
      <NavLink to="/communities">Communities</NavLink>
      {canUploadVideos(user) && <NavLink to="/videos/upload">Upload video</NavLink>}
      {canReview(user) && <NavLink to="/moderation">Review</NavLink>}
      {isAdmin(user) && <NavLink to="/admin">Admin</NavLink>}
      <NavLink to="/settings">Settings</NavLink>
    </nav>
  )
}
