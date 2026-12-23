import type { ReactNode } from 'react'
import { Link } from 'react-router'
import type { Community } from '@village/client/api/types'
import { ageRangeLabel, memberCountText } from '../lib/communityText'

interface Props {
  community: Community
  /** The Join / Leave button, or a note on why there is none. */
  action?: ReactNode
  /** Show the small "Monthly" label (My communities). */
  showKind?: boolean
}

// One community: name, short description, age range tags and member count. Never members.
export function CommunityCard({ community: c, action, showKind }: Props) {
  const headingId = `community-${c.id}`
  return (
    <li className="community-card" aria-labelledby={headingId}>
      <div className="community-card-top">
        <h3 id={headingId}><Link to={`/communities/${encodeURIComponent(c.id)}`}>{c.name}</Link></h3>
        {showKind && c.kind === 'monthly' && <span className="kind-label">Monthly</span>}
      </div>
      {c.description && <p className="community-description">{c.description}</p>}
      {c.kind === 'monthly' && c.ageLabel && c.ageLabel !== c.name && <p className="muted">{c.ageLabel}</p>}
      {c.ageRanges.length > 0 && (
        <ul className="tags" aria-label="Age ranges">
          {c.ageRanges.map((key) => <li key={key}>{ageRangeLabel(key)}</li>)}
        </ul>
      )}
      <div className="community-card-bottom">
        <span className="member-count">{memberCountText(c.memberCount)}</span>
        {action}
      </div>
    </li>
  )
}
