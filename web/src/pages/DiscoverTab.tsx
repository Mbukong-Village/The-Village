import { useEffect, useState } from 'react'
import { useSearchParams } from 'react-router'
import { communityApi } from '../api/communityApi'
import type { Community, CommunityKind, CommunityQuery } from '@village/client/api/types'
import { Alert } from '../components/Alert'
import { Button } from '../components/Button'
import { CommunityCard } from '../components/CommunityCard'
import { SelectField } from '../components/SelectField'
import { Skeleton } from '../components/Skeleton'
import { TextField } from '../components/TextField'
import { AGE_RANGES } from '@village/client/lib/childRules'
import { monthlyFor } from '../lib/communityText'
import { friendlyError } from '@village/client/lib/errors'
import { useLoad } from '../lib/useLoad'

const SEARCH_DELAY_MS = 500
const MIN_SEARCH = 2
const PAGE_SIZE = 20

// Discover: "Suggested for you", then every community, searchable and filtered by type and age.
// Filters and page live in the address (?tab=discover&q=sleep&kind=topic&age=0-11m&page=2).
export function DiscoverTab({ isParent }: { isParent: boolean }) {
  const [params, setParams] = useSearchParams()
  const q = params.get('q') ?? ''
  const kind = (params.get('kind') ?? '') as CommunityKind | ''
  const age = params.get('age') ?? ''
  const page = Math.max(Number(params.get('page')) || 1, 1)

  // What has been typed; the search runs half a second after the typing stops.
  const [text, setText] = useState(q)
  const typed = text.trim()
  const tooShort = typed.length > 0 && typed.length < MIN_SEARCH

  function update(changes: Record<string, string>) {
    setParams((prev) => {
      const next = new URLSearchParams(prev)
      for (const [k, v] of Object.entries(changes)) if (v) next.set(k, v); else next.delete(k)
      if (!('page' in changes)) next.delete('page') // new filters start on page 1
      return next
    }, { replace: true })
  }

  useEffect(() => {
    const wanted = tooShort ? '' : typed
    if (wanted === q) return
    const timer = setTimeout(() => update({ q: wanted }), SEARCH_DELAY_MS)
    return () => clearTimeout(timer)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [typed, tooShort, q])

  // Joins show at once; a join that fails is undone with a message.
  const [joined, setJoined] = useState<Record<string, Community>>({})
  const [message, setMessage] = useState<{ kind: 'error' | 'success'; text: string }>()
  const shown = (c: Community) => joined[c.id] ?? c

  async function join(c: Community) {
    setMessage(undefined)
    setJoined((j) => ({ ...j, [c.id]: { ...c, isMember: true, myStatus: 'member', memberCount: c.memberCount + 1 } }))
    try {
      const now = await communityApi.joinCommunity(c.id)
      setJoined((j) => ({ ...j, [c.id]: now }))
      setMessage({ kind: 'success', text: `You joined ${c.name}.` })
    } catch (err) {
      setJoined((j) => { const next = { ...j }; delete next[c.id]; return next })
      setMessage({ kind: 'error', text: `We couldn't join ${c.name}. ${friendlyError(err)}` })
    }
  }

  const action = (c: Community) => <JoinAction community={shown(c)} onJoin={() => join(c)} />
  const query: CommunityQuery = { q: q || undefined, kind: kind || undefined, ageRange: age || undefined, page, pageSize: PAGE_SIZE }
  const filtered = Boolean(q || kind || age)

  return (
    <div className="stack discover">
      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {isParent && <Suggested action={action} shown={shown} />}

      <section aria-labelledby="all-heading" className="stack">
        <h2 id="all-heading" className="section-title">All communities</h2>
        <div className="discover-controls" role="search">
          <TextField label="Search communities" name="q" type="search" value={text} onChange={setText} showOptional={false}
            hint={tooShort ? `Type at least ${MIN_SEARCH} letters to search.` : 'Search by name or topic.'} />
          {isParent && (
            <SelectField label="Type" name="kind" value={kind} placeholder="All types"
              options={[{ value: 'monthly', label: 'Monthly' }, { value: 'topic', label: 'Topic' }]}
              onChange={(v) => update({ kind: v })} />
          )}
          <SelectField label="Age range" name="age" value={age} placeholder="All ages"
            options={AGE_RANGES.map((r) => ({ value: r.key, label: r.label }))} onChange={(v) => update({ age: v })} />
        </div>
        <Results query={query} filtered={filtered} action={action} shown={shown}
          onPage={(p) => update({ page: p > 1 ? String(p) : '' })}
          onClear={() => { setText(''); update({ q: '', kind: '', age: '' }) }} />
      </section>
    </div>
  )
}

interface ListProps {
  action: (c: Community) => React.ReactNode
  shown: (c: Community) => Community
}

function Suggested({ action, shown }: ListProps) {
  const { data, error, loading, retry } = useLoad('suggested', () => communityApi.suggestedCommunities())
  if (data && data.length === 0) return null // nothing for this family's ages: leave the space to browsing

  return (
    <section aria-labelledby="suggested-heading" className="stack">
      <h2 id="suggested-heading" className="section-title">Suggested for you</h2>
      {loading && <Skeleton label="Loading suggestions…" lines={0} cards={1} />}
      {error !== undefined && (
        <div className="stack">
          <Alert kind="error">We couldn't load suggestions. {friendlyError(error)}</Alert>
          <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
        </div>
      )}
      {data && (
        <ul className="community-cards suggested-row" aria-label="Suggested for you">
          {data.map((c) => <CommunityCard key={c.id} community={shown(c)} action={action(c)} />)}
        </ul>
      )}
    </section>
  )
}

function Results({ query, filtered, action, shown, onPage, onClear }: ListProps & {
  query: CommunityQuery
  filtered: boolean
  onPage: (page: number) => void
  onClear: () => void
}) {
  const { data, error, loading, retry } = useLoad(JSON.stringify(query), () => communityApi.browseCommunities(query))

  if (loading) return <Skeleton label="Loading communities…" lines={0} cards={3} />
  if (error !== undefined || !data)
    return (
      <div className="stack">
        <Alert kind="error">We couldn't load communities. {friendlyError(error)}</Alert>
        <Button type="button" variant="secondary" onClick={retry}>Try again</Button>
      </div>
    )

  if (data.items.length === 0)
    return (
      <div className="empty-state">
        <h3>No communities match</h3>
        <p>{filtered ? 'Try a different search, or clear the filters to see every community.' : 'There are no communities to show yet.'}</p>
        {filtered && <button type="button" className="btn btn-primary" onClick={onClear}>Clear filters</button>}
      </div>
    )

  const pages = Math.max(Math.ceil(data.total / data.pageSize), 1)
  return (
    <>
      <p className="muted" role="status">
        {data.total === 1 ? '1 community' : `${data.total} communities`}
      </p>
      <ul className="community-cards" aria-label="All communities">
        {data.items.map((c) => <CommunityCard key={c.id} community={shown(c)} action={action(c)} />)}
      </ul>
      {pages > 1 && (
        <nav className="pager" aria-label="Pages">
          <button type="button" className="btn btn-secondary" disabled={data.page <= 1} onClick={() => onPage(data.page - 1)}>
            Previous
          </button>
          <span>Page {data.page} of {pages}</span>
          <button type="button" className="btn btn-secondary" disabled={data.page >= pages} onClick={() => onPage(data.page + 1)}>
            Next
          </button>
        </nav>
      )}
    </>
  )
}

// Join, Rejoin (a Monthly community left earlier), Joined, or who a Monthly community is for.
function JoinAction({ community: c, onJoin }: { community: Community; onJoin: () => void }) {
  if (c.isMember) return <span className="joined-label">Joined</span>
  if (c.myStatus === 'notEligible') return <span className="muted not-eligible">{monthlyFor(c)}</span>
  const label = c.myStatus === 'optedOut' ? 'Rejoin' : 'Join'
  return (
    <button type="button" className="btn btn-primary btn-small" aria-label={`${label} ${c.name}`} onClick={onJoin}>
      {label}
    </button>
  )
}
