import { Link } from 'react-router-dom'
import { FileSignature } from 'lucide-react'

/**
 * Shown on a submission or quote that is an endorsement draft's working copy of a policy.
 * Edits here stay on the draft until the endorsement is issued from the policy page.
 */
export function EndorsementDraftBanner({ policyId, submissionId, quoteId }: { policyId: string; submissionId?: string; quoteId?: string }) {
  return (
    <div className="mb-4 flex flex-wrap items-center justify-between gap-3 rounded-xl px-4 py-3 text-[13px]" style={{ background: 'var(--warn-bg)', color: 'var(--warn-fg)' }}>
      <div className="flex items-start gap-2">
        <FileSignature className="mt-0.5 h-4 w-4 shrink-0" />
        <div>
          <strong>Endorsement draft.</strong> This is a working copy of the policy. Change exposures, limits, additional interests or
          forms here and re-rate the draft quote. Nothing changes on the policy until you compare and issue the endorsement from the policy page.
        </div>
      </div>
      <div className="flex flex-wrap gap-2">
        {submissionId && <Link to={`/submissions/${submissionId}`} className="sd-btn outline sm">Draft exposures &amp; interests</Link>}
        {quoteId && <Link to={`/quotes/${quoteId}`} className="sd-btn outline sm">Draft quote / rater</Link>}
        <Link to={`/policies/${policyId}`} className="sd-btn primary sm">Back to policy to compare &amp; issue</Link>
      </div>
    </div>
  )
}
