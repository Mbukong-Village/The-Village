import { Link, Navigate } from 'react-router'
import { useAuth } from '../auth/AuthContext'
import { MainNav } from '../components/MainNav'
import { VideoFeed } from '../components/VideoFeed'
import { FEED_TEXT } from '../lib/videoFeedText'

// The home page (/home): a full-screen vertical video feed for Parents (SPEC.md Sprint 5, "The swipe
// feed (web)"). A slim bar keeps Family (the dashboard) and Communities one tap away. Anyone without
// the Parent role is sent to Communities.
export function HomeFeedPage() {
  const { user } = useAuth()
  if (!user) return null
  if (!user.roles.includes('Parent')) return <Navigate to="/communities" replace />

  return (
    <div className="feed-page">
      <header className="feed-bar">
        <Link to="/" className="wordmark">The Village</Link>
        <MainNav user={user} className="feed-nav" />
      </header>
      <main className="feed-main" aria-labelledby="feed-title">
        <h1 id="feed-title" className="visually-hidden">{FEED_TEXT.heading}</h1>
        <VideoFeed />
      </main>
    </div>
  )
}
