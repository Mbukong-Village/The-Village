// Grey placeholder shapes shown while content loads, instead of a blank screen.
// Screen readers hear one "Loading…" message; the shapes themselves are hidden from them.
export function Skeleton({ label = 'Loading…', lines = 3, cards = 0 }: { label?: string; lines?: number; cards?: number }) {
  return (
    <div role="status" className="skeleton-group">
      <span className="visually-hidden">{label}</span>
      <div aria-hidden="true" className="stack">
        {Array.from({ length: lines }, (_, i) => <div key={i} className={`skeleton skeleton-line${i === 0 ? ' skeleton-title' : ''}`} />)}
        {Array.from({ length: cards }, (_, i) => <div key={`c${i}`} className="skeleton skeleton-card" />)}
      </div>
    </div>
  )
}
