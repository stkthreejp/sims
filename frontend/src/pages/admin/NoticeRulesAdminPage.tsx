import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CalendarClock, Pencil, Plus, Save, Trash2, X } from 'lucide-react'
import { toast } from 'sonner'
import { noticeRulesApi } from '@/api/noticeRules.api'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { US_STATES } from '@/constants/usStates'
import { LOB_LABELS, type PolicyLineOfBusiness } from '@/types/quote.types'
import type { NoticeRequirementRule, NoticeRuleReasonScope, NoticeRuleType, UpsertNoticeRequirementRule } from '@/types/policy.types'
import { todayLocal } from '@/lib/utils'

const REASON_SCOPE_LABELS: Record<NoticeRuleReasonScope, string> = {
  Any: 'Any reason',
  NonPayment: 'Non-payment of premium',
  OtherThanNonPayment: 'Any reason except non-payment',
}

const NOTICE_TYPE_LABELS: Record<NoticeRuleType, string> = {
  Cancellation: 'Cancellation',
  NonRenewal: 'Non-renewal',
}

const emptyForm = (): UpsertNoticeRequirementRule => ({
  stateCode: 'GA',
  noticeType: 'Cancellation',
  reasonScope: 'Any',
  lineOfBusiness: null,
  minimumNoticeDays: 10,
  minimumMailingDays: 0,
  citation: '',
  notes: '',
  effectiveDate: todayLocal(),
  expirationDate: null,
  isActive: true,
})

/**
 * Statutory minimum notice days per state (WS13). The cancellation and non-renewal dialogs check
 * against these, and the server refuses a notice below the minimum or for a state with no rule.
 */
export function NoticeRulesAdminPage() {
  const qc = useQueryClient()
  const [form, setForm] = useState<UpsertNoticeRequirementRule>(emptyForm())
  const [editingId, setEditingId] = useState<string | null>(null)
  const [showForm, setShowForm] = useState(false)

  const { data: rules = [], isLoading } = useQuery({
    queryKey: ['notice-rules', 'all'],
    queryFn: () => noticeRulesApi.getAll(true),
  })

  const invalidate = () => qc.invalidateQueries({ queryKey: ['notice-rules'] })
  const onError = (e: unknown) =>
    toast.error((e as { response?: { data?: { errorMessage?: string } } })?.response?.data?.errorMessage ?? 'Could not save the rule')

  const reset = () => { setForm(emptyForm()); setEditingId(null); setShowForm(false) }

  const save = useMutation({
    mutationFn: () => {
      const payload: UpsertNoticeRequirementRule = {
        ...form,
        citation: form.citation?.trim() || null,
        notes: form.notes?.trim() || null,
        expirationDate: form.expirationDate || null,
      }
      return editingId ? noticeRulesApi.update(editingId, payload) : noticeRulesApi.create(payload)
    },
    onSuccess: () => { invalidate(); toast.success(editingId ? 'Rule updated' : 'Rule added'); reset() },
    onError,
  })

  const remove = useMutation({
    mutationFn: (id: string) => noticeRulesApi.remove(id),
    onSuccess: () => { invalidate(); toast.success('Rule removed') },
    onError,
  })

  const startEdit = (r: NoticeRequirementRule) => {
    const { id: _id, ...rest } = r
    setForm({ ...rest, citation: r.citation ?? '', notes: r.notes ?? '' })
    setEditingId(r.id)
    setShowForm(true)
  }

  if (isLoading) return <LoadingSpinner />

  return (
    <div className="mx-auto max-w-5xl p-6">
      <div className="mb-5 flex items-center justify-between">
        <div className="flex items-center gap-2">
          <CalendarClock className="h-5 w-5" style={{ color: 'var(--brand)' }} />
          <h1 className="text-lg font-semibold" style={{ color: 'var(--ink)' }}>Notice Rules</h1>
        </div>
        {!showForm && (
          <button onClick={() => { setForm(emptyForm()); setEditingId(null); setShowForm(true) }} className="sd-btn primary">
            <Plus className="h-4 w-4" /> Add rule
          </button>
        )}
      </div>
      <p className="mb-5 text-sm" style={{ color: 'var(--ink-3)' }}>
        The minimum notice and mailing days each state requires for cancellation and non-renewal notices, keyed in
        from the Legal Tracker. A notice can't be issued below the minimum, or for a state with no rule. The most
        specific rule wins: a line-specific rule beats an all-lines rule, then a reason-specific rule beats "Any reason".
      </p>

      {showForm && (
        <div className="sd-card mb-5">
          <div className="sd-card-body grid gap-3 sm:grid-cols-3">
            <label className="block">
              <span className="sims-field-label">State</span>
              <select className="sims-input" value={form.stateCode} onChange={(e) => setForm((f) => ({ ...f, stateCode: e.target.value }))}>
                {US_STATES.map((s) => <option key={s} value={s}>{s}</option>)}
              </select>
            </label>
            <label className="block">
              <span className="sims-field-label">Notice</span>
              <select className="sims-input" value={form.noticeType} onChange={(e) => setForm((f) => ({ ...f, noticeType: e.target.value as NoticeRuleType }))}>
                {(Object.keys(NOTICE_TYPE_LABELS) as NoticeRuleType[]).map((t) => <option key={t} value={t}>{NOTICE_TYPE_LABELS[t]}</option>)}
              </select>
            </label>
            <label className="block">
              <span className="sims-field-label">Reason</span>
              <select className="sims-input" value={form.reasonScope} onChange={(e) => setForm((f) => ({ ...f, reasonScope: e.target.value as NoticeRuleReasonScope }))}>
                {(Object.keys(REASON_SCOPE_LABELS) as NoticeRuleReasonScope[]).map((t) => <option key={t} value={t}>{REASON_SCOPE_LABELS[t]}</option>)}
              </select>
            </label>
            <label className="block">
              <span className="sims-field-label">Line of business</span>
              <select className="sims-input" value={form.lineOfBusiness ?? ''} onChange={(e) => setForm((f) => ({ ...f, lineOfBusiness: e.target.value || null }))}>
                <option value="">All lines</option>
                {(Object.keys(LOB_LABELS) as PolicyLineOfBusiness[]).map((l) => <option key={l} value={l}>{LOB_LABELS[l]}</option>)}
              </select>
            </label>
            <label className="block">
              <span className="sims-field-label">Minimum notice days</span>
              <input type="number" min={0} className="sims-input" value={form.minimumNoticeDays} onChange={(e) => setForm((f) => ({ ...f, minimumNoticeDays: Number(e.target.value) }))} />
            </label>
            <label className="block">
              <span className="sims-field-label">Minimum mailing days</span>
              <input type="number" min={0} className="sims-input" value={form.minimumMailingDays} onChange={(e) => setForm((f) => ({ ...f, minimumMailingDays: Number(e.target.value) }))} />
            </label>
            <label className="block">
              <span className="sims-field-label">Effective</span>
              <input type="date" className="sims-input" value={form.effectiveDate} onChange={(e) => setForm((f) => ({ ...f, effectiveDate: e.target.value }))} />
            </label>
            <label className="block">
              <span className="sims-field-label">Expires (optional)</span>
              <input type="date" className="sims-input" value={form.expirationDate ?? ''} onChange={(e) => setForm((f) => ({ ...f, expirationDate: e.target.value || null }))} />
            </label>
            <label className="flex items-end gap-2 pb-2 text-sm">
              <input type="checkbox" checked={form.isActive} onChange={(e) => setForm((f) => ({ ...f, isActive: e.target.checked }))} /> Active
            </label>
            <label className="block sm:col-span-3">
              <span className="sims-field-label">Citation</span>
              <input className="sims-input" placeholder="e.g. O.C.G.A. 33-24-47" value={form.citation ?? ''} onChange={(e) => setForm((f) => ({ ...f, citation: e.target.value }))} />
            </label>
            <label className="block sm:col-span-3">
              <span className="sims-field-label">Notes</span>
              <input className="sims-input" value={form.notes ?? ''} onChange={(e) => setForm((f) => ({ ...f, notes: e.target.value }))} />
            </label>
            <div className="flex gap-2 sm:col-span-3">
              <button className="sd-btn primary" disabled={save.isPending} onClick={() => save.mutate()}>
                <Save className="h-4 w-4" /> {save.isPending ? 'Saving…' : 'Save'}
              </button>
              <button className="sd-btn outline" onClick={reset}><X className="h-4 w-4" /> Cancel</button>
            </div>
          </div>
        </div>
      )}

      <div className="sd-card">
        <div className="sd-card-body p-0">
          <table className="w-full text-sm">
            <thead>
              <tr style={{ color: 'var(--ink-3)' }} className="text-left text-xs uppercase tracking-wide">
                <th className="px-4 py-2">State</th>
                <th className="px-4 py-2">Notice</th>
                <th className="px-4 py-2">Reason</th>
                <th className="px-4 py-2">Line</th>
                <th className="px-4 py-2">Minimum</th>
                <th className="px-4 py-2">Citation</th>
                <th className="px-4 py-2">Status</th>
                <th className="px-4 py-2" />
              </tr>
            </thead>
            <tbody>
              {rules.length === 0 && (
                <tr><td colSpan={8} className="px-4 py-6 text-center" style={{ color: 'var(--ink-3)' }}>No notice rules yet. Cancellation and non-renewal notices are blocked until the insured's state has one.</td></tr>
              )}
              {rules.map((r) => (
                <tr key={r.id} className="border-t" style={{ borderColor: 'var(--line-2)' }}>
                  <td className="px-4 py-2 font-medium">{r.stateCode}</td>
                  <td className="px-4 py-2">{NOTICE_TYPE_LABELS[r.noticeType]}</td>
                  <td className="px-4 py-2">{REASON_SCOPE_LABELS[r.reasonScope]}</td>
                  <td className="px-4 py-2">{r.lineOfBusiness ? LOB_LABELS[r.lineOfBusiness as PolicyLineOfBusiness] ?? r.lineOfBusiness : 'All lines'}</td>
                  <td className="px-4 py-2">{r.minimumNoticeDays} + {r.minimumMailingDays} mailing</td>
                  <td className="px-4 py-2 text-xs" style={{ color: 'var(--ink-3)' }}>{r.citation ?? ''}</td>
                  <td className="px-4 py-2">{r.isActive ? 'Active' : 'Inactive'}</td>
                  <td className="px-4 py-2 text-right whitespace-nowrap">
                    <button className="sims-icon-btn" title="Edit" onClick={() => startEdit(r)}><Pencil className="h-3.5 w-3.5" /></button>
                    <button
                      className="sims-icon-btn"
                      title="Remove"
                      onClick={() => { if (window.confirm(`Remove the ${r.stateCode} ${NOTICE_TYPE_LABELS[r.noticeType].toLowerCase()} rule?`)) remove.mutate(r.id) }}
                    >
                      <Trash2 className="h-3.5 w-3.5" />
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </div>
  )
}
