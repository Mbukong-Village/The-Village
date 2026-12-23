import { useSyncExternalStore } from 'react'

// Whether the swipe feed plays with sound. Every video starts muted; once the person unmutes, the rest
// of the feed plays with sound until the tab is closed (sessionStorage), as SPEC.md asks.
const KEY = 'village.feed-unmuted'
const listeners = new Set<() => void>()

const read = () => sessionStorage.getItem(KEY) === '1'

export function setFeedUnmuted(unmuted: boolean) {
  if (unmuted) sessionStorage.setItem(KEY, '1')
  else sessionStorage.removeItem(KEY)
  listeners.forEach((l) => l())
}

export function useFeedUnmuted(): boolean {
  return useSyncExternalStore((l) => { listeners.add(l); return () => listeners.delete(l) }, read, () => false)
}
