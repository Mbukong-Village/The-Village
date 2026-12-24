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
import { HomePage } from './pages/HomePage'

export const routes = [
  {
    element: <WideLayout />,
    children: [
      { element: <RedirectIfSignedIn />, children: [{ path: '/', element: <LandingPage /> }] },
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
          { path: '/home', element: <HomePage /> },
          { path: '/profile-setup', element: <ProfileSetupPage /> },
        ],
      },
      { path: '*', element: <Navigate to="/" replace /> },
    ],
  },
]

export const router = createBrowserRouter(routes)
