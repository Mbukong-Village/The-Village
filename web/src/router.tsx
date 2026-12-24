import { createBrowserRouter, Navigate } from 'react-router'
import { Layout, WideLayout } from './components/Layout'
import { RedirectIfSignedIn, RequireAuth } from './auth/RequireAuth'
import { LandingPage } from './pages/LandingPage'
import { LoginPage } from './pages/LoginPage'
import { RegisterPage } from './pages/RegisterPage'
import { ForgotPasswordPage } from './pages/ForgotPasswordPage'
import { ResetPasswordPage } from './pages/ResetPasswordPage'
import { VerifyEmailPage } from './pages/VerifyEmailPage'
import { ProfileSetupPage } from './pages/ProfileSetupPage'
import { FamilyDashboardPage } from './pages/FamilyDashboardPage'
import { ChildProfilePage } from './pages/ChildProfilePage'
import { CommunitiesPage } from './pages/CommunitiesPage'
import { CommunityDetailPage } from './pages/CommunityDetailPage'
import { PostDetailPage } from './pages/PostDetailPage'
import { ModerationPage } from './pages/ModerationPage'
import { AdminPage } from './pages/AdminPage'
import { VideoUploadPage } from './pages/VideoUploadPage'
import { HomeFeedPage } from './pages/HomeFeedPage'
import { SettingsPage } from './pages/SettingsPage'
import { VideoPage } from './pages/VideoPage'

export const routes = [
  // Where every login lands: the full-screen video feed, with its own bar instead of the site header.
  { element: <RequireAuth />, children: [{ path: '/home', element: <HomeFeedPage /> }] },
  {
    element: <WideLayout />,
    children: [
      { element: <RedirectIfSignedIn />, children: [{ path: '/', element: <LandingPage /> }] },
      {
        element: <RequireAuth />,
        children: [
          // The Family Dashboard (it was /home until the video feed took that place).
          { path: '/dashboard', element: <FamilyDashboardPage /> },
          { path: '/communities', element: <CommunitiesPage /> },
          { path: '/communities/:id', element: <CommunityDetailPage /> },
          { path: '/communities/:id/posts/:postId', element: <PostDetailPage /> },
          // The team's pages; each tells anyone without the role that it isn't for them.
          { path: '/moderation', element: <ModerationPage /> },
          { path: '/admin', element: <AdminPage /> },
          // Creators (Mentors, Specialists, Admins); others are told it isn't for them.
          { path: '/videos/upload', element: <VideoUploadPage /> },
          // One video: the page a Share link opens (members of its community; others are asked to join).
          { path: '/videos/:id', element: <VideoPage /> },
        ],
      },
    ],
  },
  {
    element: <Layout />,
    children: [
      {
        element: <RedirectIfSignedIn />,
        children: [
          { path: '/login', element: <LoginPage /> },
          { path: '/register', element: <RegisterPage /> },
          { path: '/forgot-password', element: <ForgotPasswordPage /> },
        ],
      },
      // Reachable signed in or out: these links come from emails.
      { path: '/reset-password', element: <ResetPasswordPage /> },
      { path: '/verify-email', element: <VerifyEmailPage /> },
      {
        element: <RequireAuth />,
        children: [
          { path: '/profile-setup', element: <ProfileSetupPage /> },
          { path: '/children/new', element: <ChildProfilePage /> },
          { path: '/children/:id', element: <ChildProfilePage /> },
          { path: '/settings', element: <SettingsPage /> },
        ],
      },
      { path: '*', element: <Navigate to="/" replace /> },
    ],
  },
]

export const router = createBrowserRouter(routes)
