import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Mail, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { adminWorkflowsApi } from '@/api/admin.api'
import { documentTemplatesApi } from '@/api/documentTemplates.api'
import { getApiErrorMessage } from '@/lib/apiError'
import type { WorkflowEmailAction, WorkflowTemplate, SystemEventField } from '@/types/task.types'
import type { OutboundCommunicationPurpose } from '@/types/outboundCommunication.types'

const PURPOSES: OutboundCommunicationPurpose[] = [
  'Binder', 'PolicyIssue', 'Endorsement', 'RenewalInvitation', 'CancellationNotice', 'NonRenewalNotice',
  'Proposal', 'InternalReferral', 'CarrierReporting', 'Other',
]

const EXISTING_DOC_TYPES: { value: string; label: string }[] = [
  { value: 'Binder', label: 'Binder' },
  { value: 'Invoice', label: 'Invoice' },
  { value: 'IssuedPolicyPacket', label: 'Issued policy packet' },
  { value: 'DeclarationsPage', label: 'Declarations page' },
  { value: 'Endorsement', label: 'Endorsement' },
  { value: 'CertificateOfInsurance', label: 'Certificate of insurance' },
  { value: 'CancellationNonRenewal', label: 'Cancellation / non-renewal notice' },
  { value: 'ProposalQuoteLetter', label: 'Proposal / quote letter' },
]

const RECIPIENT_TOKENS = ['Agent', 'Underwriter', 'AssistantUW', 'Insured']

function newAction(order: number): WorkflowEmailAction {
  return {
    name: '',
    stepOrder: order,
    isActive: true,
    triggerCondition: '',
    emailTemplateId: '',
    purpose: 'Other',
    toRecipients: 'Agent',
    ccRecipients: '',
    replyTo: '',
    attachmentTemplateIds: [],
    attachExistingDocumentTypes: [],
    sendMode: 'Draft',
    sendDateFormula: '',
    onlyIfPolicyActive: true,
  }
}

/** Emails a workflow sends when its trigger event fires (draft for review, or sent automatically). */
export function WorkflowEmailActionsEditor({ template, eventFields }: { template: WorkflowTemplate; eventFields: SystemEventField[] }) {
  const qc = useQueryClient()
  const [actions, setActions] = useState<WorkflowEmailAction[] | null>(null)
  const display = actions ?? template.emailActions ?? []

  const { data: templates = [] } = useQuery({
    queryKey: ['document-templates', 'all-for-workflow-emails'],
    queryFn: () => documentTemplatesApi.getAll(undefined, false),
  })
  const emailTemplates = templates.filter((t) => t.kind !== 'Document')
  const documentTemplates = templates.filter((t) => t.kind !== 'Email')
  const dateFields = eventFields.filter((f) => f.kind === 'date').map((f) => f.name)

  const { mutate: save, isPending: saving } = useMutation({
    mutationFn: () => adminWorkflowsApi.setEmailActions(template.id, display.map((a, i) => ({ ...a, stepOrder: i + 1 }))),
    onSuccess: () => {
      toast.success('Emails saved')
      qc.invalidateQueries({ queryKey: ['admin', 'workflow', template.id] })
      qc.invalidateQueries({ queryKey: ['admin', 'workflows'] })
      setActions(null)
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Save failed')),
  })

  function update(i: number, patch: Partial<WorkflowEmailAction>) {
    setActions(display.map((a, idx) => (idx === i ? { ...a, ...patch } : a)))
  }

  function toggleToken(i: number, field: 'toRecipients' | 'ccRecipients', token: string) {
    const current = (display[i][field] ?? '').split(/[;,]/).map((s) => s.trim()).filter(Boolean)
    const has = current.some((c) => c.toLowerCase() === token.toLowerCase())
    const next = has ? current.filter((c) => c.toLowerCase() !== token.toLowerCase()) : [...current, token]
    update(i, { [field]: next.join(', ') })
  }

  function hasToken(value: string | null | undefined, token: string) {
    return (value ?? '').split(/[;,]/).some((s) => s.trim().toLowerCase() === token.toLowerCase())
  }

  return (
    <div className="space-y-3 border-t pt-4">
      <div className="flex items-center justify-between">
        <div>
          <h4 className="flex items-center gap-2 text-sm font-semibold text-slate-700"><Mail className="h-4 w-4" /> Emails</h4>
          <p className="text-xs text-slate-500">Sent when {template.triggerEventName} fires. Drafts appear on the policy transaction's Communications for review; every email is logged under Admin › Automated Emails.</p>
        </div>
        <div className="flex gap-2">
          {actions !== null && (
            <>
              <button onClick={() => setActions(null)} className="px-3 py-1.5 border rounded-lg text-sm">Discard</button>
              <button disabled={saving} onClick={() => save()} className="px-3 py-1.5 bg-blue-600 text-white rounded-lg text-sm disabled:opacity-50">Save Emails</button>
            </>
          )}
          <button onClick={() => setActions([...display, newAction(display.length + 1)])} className="flex items-center gap-1 px-3 py-1.5 border rounded-lg text-sm hover:bg-slate-50">
            <Plus className="h-3.5 w-3.5" /> Add Email
          </button>
        </div>
      </div>

      {display.length === 0 ? (
        <p className="text-sm text-slate-400">No emails. Add one to email the agent (or anyone else) when this event happens.</p>
      ) : (
        display.map((a, i) => (
          <div key={a.id ?? `new-${i}`} className="border rounded-lg p-4 space-y-3 bg-slate-50">
            <div className="flex items-center justify-between">
              <span className="text-xs font-semibold text-slate-500 uppercase">Email {i + 1}</span>
              <div className="flex items-center gap-3">
                <label className="flex items-center gap-1 text-xs text-slate-600">
                  <input type="checkbox" checked={a.isActive} onChange={(e) => update(i, { isActive: e.target.checked })} /> Active
                </label>
                <button onClick={() => setActions(display.filter((_, idx) => idx !== i))} className="text-slate-400 hover:text-red-500" title="Remove email">
                  <Trash2 className="h-3.5 w-3.5" />
                </button>
              </div>
            </div>

            <div className="grid grid-cols-2 gap-3">
              <div>
                <label className="text-xs text-slate-500 block mb-1">Name *</label>
                <input value={a.name} onChange={(e) => update(i, { name: e.target.value })} placeholder="e.g. Binder and invoice to agent" className="w-full border rounded-lg px-3 py-2 text-sm" />
              </div>
              <div>
                <label className="text-xs text-slate-500 block mb-1">Email template *</label>
                <select value={a.emailTemplateId} onChange={(e) => update(i, { emailTemplateId: e.target.value })} className="w-full border rounded-lg px-3 py-2 text-sm bg-white">
                  <option value="">Select…</option>
                  {emailTemplates.map((t) => <option key={t.id} value={t.id}>{t.name}</option>)}
                </select>
                {emailTemplates.length === 0 && <p className="mt-1 text-xs text-amber-700">No email templates yet. Add one in the Doc Library (kind Email).</p>}
              </div>

              <div>
                <label className="text-xs text-slate-500 block mb-1">To *</label>
                <div className="flex flex-wrap gap-2 mb-1">
                  {RECIPIENT_TOKENS.map((t) => (
                    <label key={t} className="flex items-center gap-1 text-xs text-slate-600">
                      <input type="checkbox" checked={hasToken(a.toRecipients, t)} onChange={() => toggleToken(i, 'toRecipients', t)} /> {t === 'AssistantUW' ? 'Assistant UW' : t}
                    </label>
                  ))}
                </div>
                <input value={a.toRecipients} onChange={(e) => update(i, { toRecipients: e.target.value })} placeholder="Agent, or an email address" className="w-full border rounded-lg px-3 py-2 text-sm" />
              </div>
              <div>
                <label className="text-xs text-slate-500 block mb-1">CC</label>
                <div className="flex flex-wrap gap-2 mb-1">
                  {RECIPIENT_TOKENS.map((t) => (
                    <label key={t} className="flex items-center gap-1 text-xs text-slate-600">
                      <input type="checkbox" checked={hasToken(a.ccRecipients, t)} onChange={() => toggleToken(i, 'ccRecipients', t)} /> {t === 'AssistantUW' ? 'Assistant UW' : t}
                    </label>
                  ))}
                </div>
                <input value={a.ccRecipients ?? ''} onChange={(e) => update(i, { ccRecipients: e.target.value })} placeholder="optional" className="w-full border rounded-lg px-3 py-2 text-sm" />
              </div>

              <div>
                <label className="text-xs text-slate-500 block mb-1">Attach (generate from Doc Library)</label>
                <div className="max-h-28 overflow-y-auto rounded-lg border bg-white px-3 py-2 space-y-1">
                  {documentTemplates.length === 0 && <p className="text-xs text-slate-400">No document templates.</p>}
                  {documentTemplates.map((t) => (
                    <label key={t.id} className="flex items-center gap-2 text-xs text-slate-700">
                      <input
                        type="checkbox"
                        checked={a.attachmentTemplateIds.includes(t.id)}
                        onChange={(e) => update(i, {
                          attachmentTemplateIds: e.target.checked
                            ? [...a.attachmentTemplateIds, t.id]
                            : a.attachmentTemplateIds.filter((x) => x !== t.id),
                        })}
                      />
                      {t.name}
                    </label>
                  ))}
                </div>
                <p className="mt-1 text-xs text-slate-400">Generated as PDFs when the email is built (e.g. your binder template and Standard Invoice).</p>
              </div>
              <div>
                <label className="text-xs text-slate-500 block mb-1">Attach (newest document already on file)</label>
                <div className="max-h-28 overflow-y-auto rounded-lg border bg-white px-3 py-2 space-y-1">
                  {EXISTING_DOC_TYPES.map((d) => (
                    <label key={d.value} className="flex items-center gap-2 text-xs text-slate-700">
                      <input
                        type="checkbox"
                        checked={a.attachExistingDocumentTypes.includes(d.value)}
                        onChange={(e) => update(i, {
                          attachExistingDocumentTypes: e.target.checked
                            ? [...a.attachExistingDocumentTypes, d.value]
                            : a.attachExistingDocumentTypes.filter((x) => x !== d.value),
                        })}
                      />
                      {d.label}
                    </label>
                  ))}
                </div>
              </div>

              <div>
                <label className="text-xs text-slate-500 block mb-1">When</label>
                <input
                  value={a.sendDateFormula ?? ''}
                  onChange={(e) => update(i, { sendDateFormula: e.target.value })}
                  placeholder="blank = right away, or e.g. ExpirationDate-90d"
                  className="w-full border rounded-lg px-3 py-2 text-sm"
                />
                <p className="mt-1 text-xs text-slate-400">
                  Blank sends a few minutes after the event. A formula sends at 8 AM Eastern on that date
                  {dateFields.length > 0 && <> (dates on this event: {dateFields.map((f) => <code key={f} className="mx-0.5 text-slate-500">{f}</code>)})</>}.
                </p>
              </div>
              <div>
                <label className="text-xs text-slate-500 block mb-1">Review</label>
                <select value={a.sendMode} onChange={(e) => update(i, { sendMode: e.target.value as WorkflowEmailAction['sendMode'] })} className="w-full border rounded-lg px-3 py-2 text-sm bg-white">
                  <option value="Draft">Create a draft for review (recommended)</option>
                  <option value="Automatic">Send automatically</option>
                </select>
                <label className="mt-2 flex items-center gap-2 text-xs text-slate-600">
                  <input type="checkbox" checked={a.onlyIfPolicyActive} onChange={(e) => update(i, { onlyIfPolicyActive: e.target.checked })} />
                  Skip if the policy is no longer active (cancelled, non-renewed, expired or renewed) on the send date
                </label>
              </div>

              <div>
                <label className="text-xs text-slate-500 block mb-1">Purpose</label>
                <select value={a.purpose} onChange={(e) => update(i, { purpose: e.target.value })} className="w-full border rounded-lg px-3 py-2 text-sm bg-white">
                  {PURPOSES.map((p) => <option key={p} value={p}>{p.replace(/([a-z])([A-Z])/g, '$1 $2')}</option>)}
                </select>
              </div>
              <div>
                <label className="text-xs text-slate-500 block mb-1">Reply-to</label>
                <input value={a.replyTo ?? ''} onChange={(e) => update(i, { replyTo: e.target.value })} placeholder="blank = the underwriter on the account" className="w-full border rounded-lg px-3 py-2 text-sm" />
              </div>

              <div className="col-span-2">
                <label className="text-xs text-slate-500 block mb-1">Only when</label>
                <input value={a.triggerCondition ?? ''} onChange={(e) => update(i, { triggerCondition: e.target.value })} placeholder="optional, e.g. TransactionType=NewBusiness && State=GA" className="w-full border rounded-lg px-3 py-2 text-sm" />
              </div>
            </div>
          </div>
        ))
      )}
    </div>
  )
}
