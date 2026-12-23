import { useRef, useState, type KeyboardEvent } from 'react'
import { useSearchParams } from 'react-router'
import { communityApi } from '../api/communityApi'
import type { Community } from '@village/client/api/types'
import { useAuth } from '../auth/AuthContext'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { CommunityCard } from '../components/CommunityCard'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { Skeleton } from '../components/Skeleton'
import { leaveExplanation } from '../lib/communityText'
import { friendlyError } from '@village/client/lib/errors'
import { useLoad } from '../lib/useLoad'
import { DiscoverTab } from './DiscoverTab'
import { CommunitiesClosed } from '../components/CommunitiesClosed'
import { canUseCommunities } from '../lib/communityAccess'

const TABS = [
  { id: 'mine', label: 'My communities' },
  { id: 'discover', label: 'Discover' },
] as const
type TabId = (typeof TABS)[number]['id']

// The Communities area: the communities I'm in, and finding new ones. The open tab is kept in the
// address (?tab=discover), so Back and shared links work.
export function CommunitiesPage() {
  const { user } = useAuth()
  if (user && !canUseCommunities(user)) return <CommunitiesClosed pendingRoles={user.pendingRoles} />
  return <CommunitiesTabs isParent={!!user?.roles.includes('Parent')} />
}

function CommunitiesTabs({ isParent }: { isParent: boolean }) {
  const [params, setParams] = useSearchParams()
  const tab: TabId = params.get('tab') === 'discover' ? 'discover' : 'mine'
  const tabRefs = useRef<Record<TabId, HTMLButtonElement | null>>({ mine: null, discover: null })

  const open = (id: TabId, focus = false) => {
    setParams(id === 'mine' ? {} : { tab: id }, { replace: true })
    if (focus) tabRefs.current[id]?.focus()
  }

  // Arrow keys, Home and End move between tabs (the usual tablist keys).
  function onTabKeyDown(e: KeyboardEvent) {
    const i = TABS.findIndex((t) => t.id === tab)
    const next = { ArrowRight: i + 1, ArrowLeft: i - 1, Home: 0, End: TABS.length - 1 }[e.key]
    if (next === undefined) return
    e.preventDefault()
    open(TABS[(next + TABS.length) % TABS.length].id, true)
  }

  return (
    <main className="dashboard communities">
      <header className="dashboard-header">
        <h1>Communities</h1>
      </header>

      <div role="tablist" aria-label="Communities" className="tabs" onKeyDown={onTabKeyDown}>
        {TABS.map((t) => (
          <button key={t.id} ref={(el) => { tabRefs.current[t.id] = el }} type="button" role="tab"
            id={`tab-${t.id}`} aria-controls={`panel-${t.id}`} aria-selected={tab === t.id}
            tabIndex={tab === t.id ? 0 : -1} className="tab" onClick={() => open(t.id)}>
            {t.label}
          </button>
        ))}
      </div>

      <section role="tabpanel" id={`panel-${tab}`} aria-labelledby={`tab-${tab}`} className="tab-panel">
        {tab === 'mine' ? <MyCommunities onDiscover={() => open('discover', true)} /> : <DiscoverTab isParent={isParent} />}
      </section>
    </main>
  )
}

function MyCommunities({ onDiscover }: { onDiscover: () => void }) {
  const { data, error, loading, retry } = useLoad('mine', () => communityApi.myCommunities())
  // Left communities disappear at once; one that fails to leave comes back with a message.
  const [left, setLeft] = useState<ReadonlySet<string>>(new Set())
  const [confirming, setConfirming] = useState<Community>()
  const [message, setMessage] = useState<{ kind: 'error' | 'success'; text: string }>()

  async function leave(c: Community) {
    setConfirming(undefined)
    setMessage(undefined)
    setLeft((s) => new Set(s).add(c.id))
    try {
      await communityApi.leaveCommunity(c.id)
      setMessage({ kind: 'success', text: `You left ${c.name}.` })
    } catch (err) {
      setLeft((s) => { const next = new Set(s); next.delete(c.id); return next })
      setMessage({ kind: 'error', text: `We couldn't leave ${c.name}. ${friendlyError(err)}` })
    }
  }

  if (loading) return <Skeleton label="Loading your communities…" lines={0} cards={3} />
  if (error !== undefined)
    return (
      <div className="stack">
        <Alert kind="error">We couldn't load your communities. {friendlyError(error)}</Alert>
        <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
      </div>
    )

  const mine = (data ?? []).filter((c) => !left.has(c.id))
  return (
    <div className="stack">
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {mine.length === 0 ? (
        <div className="empty-state">
          <h3>No communities yet</h3>
          <p>
            Communities are where parents share what's working for them. Add a child to join parents with children
            the same age, or find a topic that matters to you.
          </p>
          <button type="button" className="btn btn-primary btn-large" onClick={onDiscover}>Discover communities</button>
        </div>
      ) : (
        <ul className="community-cards" aria-label="My communities">
          {mine.map((c) => (
            <CommunityCard key={c.id} community={c} showKind
              action={(
                <button type="button" className="btn btn-secondary btn-small" aria-label={`Leave ${c.name}`}
                  onClick={() => setConfirming(c)}>
                  Leave
                </button>
              )} />
          ))}
        </ul>
      )}
      {confirming && (
        <ConfirmDialog title={`Leave ${confirming.name}?`} confirmLabel="Leave" busyLabel="Leaving…"
          onConfirm={() => leave(confirming)} onCancel={() => setConfirming(undefined)}>
          <p>{leaveExplanation(confirming)}</p>
        </ConfirmDialog>
      )}
    </div>
  )
}
