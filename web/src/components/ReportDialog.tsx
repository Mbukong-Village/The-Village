import { useState } from 'react'
import type { ReportReason } from '@village/client/api/types'
import { REPORT_NOTE_MAX, REPORT_REASONS } from '@village/client/lib/postText'
import { ConfirmDialog } from './ConfirmDialog'

// Report a post or comment: a reason (required) and an optional note.
export function ReportDialog({ noun, busy, onCancel, onReport }: {
  noun: 'post' | 'comment' | 'video'
  busy: boolean
  onCancel: () => void
  onReport: (reason: ReportReason, note: string) => void
}) {
  const [reason, setReason] = useState<ReportReason>()
  const [note, setNote] = useState('')
  return (
    <ConfirmDialog title={`Report this ${noun}?`} confirmLabel="Send report" busyLabel="Sending…" busy={busy}
      confirmDisabled={!reason} onCancel={onCancel} onConfirm={() => reason && onReport(reason, note)}>
      <p>A moderator will check it against the house rules.</p>
      <fieldset className="report-reasons">
        <legend>What's wrong with it?</legend>
        {REPORT_REASONS.map((r) => (
          <label key={r.value} className="radio-row">
            <input type="radio" name="report-reason" value={r.value} checked={reason === r.value}
              onChange={() => setReason(r.value)} disabled={busy} />
            {r.label}
          </label>
        ))}
      </fieldset>
      <div className="field">
        <label htmlFor="report-note">Anything else we should know? (optional)</label>
        <textarea id="report-note" rows={3} maxLength={REPORT_NOTE_MAX} value={note}
          onChange={(e) => setNote(e.target.value)} disabled={busy} />
      </div>
    </ConfirmDialog>
  )
}
