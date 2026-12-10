import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Eye, Play, RotateCcw, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { adminAutomatedEmailsApi } from '@/api/admin.api'
import { PageHeader } from '@/components/common/PageHeader'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { ErrorState } from '@/components/common/ErrorState'
import { EmailDraftReviewDrawer } from '@/components/communications/EmailDraftReviewDrawer'
import { getApiErrorMessage } from '@/lib/apiError'
import type { AutomatedEmail, AutomatedEmailStatus } from '@/types/task.types'

const FILTERS: { label: string; value?: AutomatedEmailStatus }[] = [
  { label: 'All' },
  { label: 'Scheduled', value: 'Pending' },
  { label: 'Awaiting review', value: 'DraftCreated' },
  { label: 'Sent', value: 'Sent' },
  { label: 'Failed', value: 'Failed' },
  { label: 'Skipped', value: 'Skipped' },
  { label: 'Cancelled', value: 'Cancelled' },
]

const STATUS_LABEL: Record<AutomatedEmailStatus, string> = {
  Pending: 'Scheduled',
  Processing: 'Building',
  DraftCreated: 'Draft',
  Sent: 'Sent',
  Skipped: 'Skipped',
  Failed: 'Failed',
  Cancelled: 'Cancelled',
}

const STATUS_CLASS: Record<AutomatedEmailStatus, string> = {
  Pending: 'bg-sky-50 text-sky-700',
  Processing: 'bg-sky-50 text-sky-700',
  DraftCreated: 'bg-amber-50 text-amber-700',
  Sent: 'bg-emerald-50 text-emerald-700',
  Skipped: 'bg-slate-100 text-slate-600',
  Failed: 'bg-red-50 text-red-700',
  Cancelled: 'bg-slate-100 text-slate-500',
}

function formatDateTime(value: string | null) {
  if (!value) return '—'
  return new Date(value).toLocaleString(undefined, { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
}

/** Queue and log of the emails workflow email rules have scheduled, drafted or sent. */
export function AutomatedEmailsAdminPage() {
  const qc = useQueryClient()
  const [status, setStatus] = useState<AutomatedEmailStatus | undefined>(undefined)
  const [reviewId, setReviewId] = useState<string | null>(null)

  const { data: emails = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: ['admin', 'automated-emails', status],
    queryFn: () => adminAutomatedEmailsApi.getAll(status),
  })
  const refresh = () => qc.invalidateQueries({ queryKey: ['admin', 'automated-emails'] })

  const cancel = useMutation({
    mutationFn: (id: string) => adminAutomatedEmailsApi.cancel(id),
    onSuccess: () => { toast.success('Email cancelled'); refresh() },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Cancel failed')),
  })
  const retry = useMutation({
    mutationFn: (id: string) => adminAutomatedEmailsApi.retry(id),
    onSuccess: () => { toast.success('Queued again'); refresh() },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Retry failed')),
  })
  const runDue = useMutation({
    mutationFn: () => adminAutomatedEmailsApi.runDue(),
    onSuccess: (r) => { toast.success(r.processed === 0 ? 'Nothing is due' : `Processed ${r.processed} email${r.processed === 1 ? '' : 's'}`); refresh() },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Run failed')),
  })

  return (
    <div className="p-6 space-y-5">
      <PageHeader
        title="Automated Emails"
        subtitle="Emails scheduled, drafted or sent by workflow email rules (set up under Workflows)."
        action={
          <button onClick={() => runDue.mutate()} disabled={runDue.isPending} className="flex items-center gap-2 px-4 py-2 border rounded-lg text-sm hover:bg-slate-50 disabled:opacity-50">
            <Play className="h-4 w-4" /> Process due now
          </button>
        }
      />

      <div className="flex flex-wrap gap-2">
        {FILTERS.map((f) => (
          <button
            key={f.label}
            onClick={() => setStatus(f.value)}
            className={`px-3 py-1.5 rounded-full text-xs border ${status === f.value ? 'bg-blue-600 text-white border-blue-600' : 'bg-white text-slate-600 hover:bg-slate-50'}`}
          >
            {f.label}
          </button>
        ))}
      </div>

      {isLoading ? <LoadingSpinner /> : isError ? <ErrorState error={error} onRetry={refetch} /> : emails.length === 0 ? (
        <div className="bg-white border rounded-lg p-8 text-center text-sm text-slate-400">No automated emails{status ? ' with this status' : ' yet'}.</div>
      ) : (
        <div className="bg-white border rounded-lg overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-slate-50 text-xs text-slate-500 uppercase">
              <tr>
                <th className="text-left px-4 py-2">Email</th>
                <th className="text-left px-4 py-2">Policy</th>
                <th className="text-left px-4 py-2">Send date</th>
                <th className="text-left px-4 py-2">Status</th>
                <th className="text-left px-4 py-2">Details</th>
                <th className="px-4 py-2" />
              </tr>
            </thead>
            <tbody>
              {emails.map((e) => <Row key={e.id} email={e} onReview={setReviewId} onCancel={(id) => cancel.mutate(id)} onRetry={(id) => retry.mutate(id)} />)}
            </tbody>
          </table>
        </div>
      )}

      <EmailDraftReviewDrawer communicationId={reviewId} onClose={() => setReviewId(null)} onChanged={refresh} />
    </div>
  )
}

function Row({ email: e, onReview, onCancel, onRetry }: {
  email: AutomatedEmail
  onReview: (communicationId: string) => void
  onCancel: (id: string) => void
  onRetry: (id: string) => void
}) {
  const commNote = e.communicationStatus && e.communicationStatus !== 'Draft' && e.status === 'DraftCreated'
    ? ` (draft ${e.communicationStatus.toLowerCase()})`
    : ''
  return (
    <tr className="border-t align-top">
      <td className="px-4 py-3">
        <p className="font-medium text-slate-800">{e.actionName}</p>
        <p className="text-xs text-slate-500">{e.workflowTemplateName} · {e.eventName} · {e.sendMode === 'Draft' ? 'review first' : 'sends automatically'}</p>
        {e.subject && <p className="text-xs text-slate-600 mt-1">“{e.subject}” → {e.toAddress}</p>}
      </td>
      <td className="px-4 py-3">
        {e.policyId ? <Link to={`/policies/${e.policyId}`} className="text-blue-600 hover:underline">{e.policyNumber ?? 'Policy'}</Link> : <span className="text-slate-400">—</span>}
      </td>
      <td className="px-4 py-3 whitespace-nowrap">{formatDateTime(e.dueAt)}</td>
      <td className="px-4 py-3">
        <span className={`inline-block rounded-full px-2 py-0.5 text-xs ${STATUS_CLASS[e.status]}`}>{STATUS_LABEL[e.status]}{commNote}</span>
      </td>
      <td className="px-4 py-3 text-xs text-slate-600 max-w-md">{e.note ?? ''}</td>
      <td className="px-4 py-3">
        <div className="flex justify-end gap-1">
          {e.outboundCommunicationId && (
            <button className="sims-icon-btn hover:text-sky-600" title={e.communicationStatus === 'Draft' ? 'Review and send' : 'View email'} onClick={() => onReview(e.outboundCommunicationId!)}>
              <Eye className="h-4 w-4" />
            </button>
          )}
          {(e.status === 'Pending' || (e.status === 'Failed' && !e.outboundCommunicationId)) && (
            <button className="sims-icon-btn hover:text-red-600" title="Cancel" onClick={() => { if (confirm('Cancel this email? It will not be sent.')) onCancel(e.id) }}>
              <XCircle className="h-4 w-4" />
            </button>
          )}
          {(e.status === 'Failed' || e.status === 'Skipped' || e.status === 'Cancelled') && !e.outboundCommunicationId && (
            <button className="sims-icon-btn hover:text-sky-600" title="Retry now" onClick={() => onRetry(e.id)}>
              <RotateCcw className="h-4 w-4" />
            </button>
          )}
        </div>
      </td>
    </tr>
  )
}
