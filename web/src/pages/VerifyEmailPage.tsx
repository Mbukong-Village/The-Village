import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { authApi } from '../api/authApi'
import { ApiError } from '@village/client/api/types'
import { Alert } from '../components/Alert'
import { friendlyError } from '@village/client/lib/errors'

type State = { kind: 'verifying' } | { kind: 'done' } | { kind: 'failed'; message: string }

// Opened from the emailed link: /verify-email?userId=…&token=…  Verifies as soon as it loads.
export function VerifyEmailPage() {
  const [params] = useSearchParams()
  const userId = params.get('userId') ?? ''
  const token = params.get('token') ?? ''
  const incomplete = !userId || !token
  const [state, setState] = useState<State>({ kind: 'verifying' })
  const started = useRef(false)

  useEffect(() => {
    if (incomplete || started.current) return
    started.current = true // only once, even when React runs effects twice in development
    authApi.verifyEmail(userId, token).then(
      () => setState({ kind: 'done' }),
      (err) => setState({
        kind: 'failed',
        message: err instanceof ApiError && err.title === 'invalid_link'
          ? 'This verification link is invalid or has expired.'
          : friendlyError(err),
      }),
    )
  }, [incomplete, userId, token])

  if (incomplete) return <Failed message="This verification link is incomplete. Open the link from your email again, or copy the whole address." />
  if (state.kind === 'failed') return <Failed message={state.message} />
  if (state.kind === 'verifying') {
    return (
      <div className="stack">
        <h1>Verifying your email…</h1>
        <p className="muted" role="status">This only takes a moment.</p>
      </div>
    )
  }
  return (
    <div className="stack">
      <h1>Email verified</h1>
      <Alert kind="success">Thanks! Your email is confirmed and your account is ready.</Alert>
      <Link to="/login">Log in</Link>
    </div>
  )
}

function Failed({ message }: { message: string }) {
  return (
    <div className="stack">
      <h1>We couldn’t verify your email</h1>
      <Alert kind="error">{message}</Alert>
      <p className="muted">If you’ve already verified, you can log in now.</p>
      <Link to="/login">Go to log in</Link>
    </div>
  )
}
