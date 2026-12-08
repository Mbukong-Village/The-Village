import { useEffect, useState } from 'react'

interface Settled<T> {
  token: string
  data?: T
  error?: unknown
}

/*
 * Loads data for a page section. `key` identifies what is loaded (e.g. a child's id); when it
 * changes, or retry() is called, the section shows loading again until the new result arrives.
 * State is only set when a request settles, and results of stale requests are ignored.
 */
export function useLoad<T>(key: string, load: () => Promise<T>) {
  const [attempt, setAttempt] = useState(0)
  const [settled, setSettled] = useState<Settled<T>>({ token: '' })
  const token = `${key}#${attempt}`

  useEffect(() => {
    let current = true
    load().then(
      (data) => { if (current) setSettled({ token, data }) },
      (error: unknown) => { if (current) setSettled({ token, error }) },
    )
    return () => { current = false }
    // `load` is a fresh function each render; `token` says when to load again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [token])

  const loading = settled.token !== token
  return {
    loading,
    data: loading ? undefined : settled.data,
    error: loading ? undefined : settled.error,
    retry: () => setAttempt((a) => a + 1),
  }
}
