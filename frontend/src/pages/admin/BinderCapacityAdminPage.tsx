import { useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { binderCapacityApi } from '@/api/binderCapacity.api'
import { programConfigurationsApi } from '@/api/programConfigurations.api'
import { PageHeader } from '@/components/common/PageHeader'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { ErrorState } from '@/components/common/ErrorState'
import { getApiErrorMessage } from '@/lib/apiError'
import { formatCurrency, formatDate } from '@/lib/utils'
import { LOB_LABELS } from '@/types/quote.types'
import type {
  BinderCapacityLimitUpsert,
  BinderCapacityStatus,
  BinderCapacityUtilization,
} from '@/types/binderCapacity.types'

const QUERY_KEY = ['admin', 'binder-capacity', 'limits']

const emptyForm = (): BinderCapacityLimitUpsert => ({
  programCarrierLineOfBusinessId: '',
  stateCode: null,
  binderReference: null,
  periodStart: '',
  periodEnd: '',
  premiumLimit: 0,
  premiumBasis: 'Gross',
  warnAtPercent: 85,
  blockAtPercent: 100,
  isActive: true,
  notes: null,
})

const STATUS_STYLE: Record<BinderCapacityStatus, { label: string; fg: string; bg: string }> = {
  Ok: { label: 'Within capacity', fg: 'var(--good-fg)', bg: 'var(--good-bg)' },
  Warning: { label: 'Nearing limit', fg: 'var(--warn-fg)', bg: 'var(--warn-bg)' },
  OverLimit: { label: 'Over limit', fg: 'var(--bad-fg)', bg: 'var(--bad-bg)' },
}

export function CapacityStatusPill({ status }: { status: BinderCapacityStatus }) {
  const s = STATUS_STYLE[status]
  return (
    <span className="inline-flex rounded-full px-2 py-0.5 text-[11px] font-semibold" style={{ color: s.fg, background: s.bg }}>
      {s.label}
    </span>
  )
}

function UtilizationBar({ limit }: { limit: BinderCapacityUtilization }) {
  const pct = Math.max(0, Math.min(100, limit.utilizationPercent))
  const color = STATUS_STYLE[limit.status].fg
  return (
    <div className="min-w-[140px]">
      <div className="h-2 w-full rounded-full" style={{ background: 'var(--surface-2)' }}>
        <div className="h-2 rounded-full" style={{ width: `${pct}%`, background: color }} />
      </div>
      <div className="mt-1 text-[11px]" style={{ color: 'var(--ink-3)' }}>
        {limit.utilizationPercent.toFixed(1)}% · warn {limit.warnAtPercent}% · refer over {limit.blockAtPercent}%
      </div>
    </div>
  )
}

export function BinderCapacityAdminPage() {
  const qc = useQueryClient()
  const [form, setForm] = useState<BinderCapacityLimitUpsert | null>(null)
  const [editingId, setEditingId] = useState<string | null>(null)

  const { data: limits = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: QUERY_KEY,
    queryFn: () => binderCapacityApi.getLimits(true),
  })
  const { data: programs = [] } = useQuery({
    queryKey: ['admin', 'program-configurations', 'all'],
    queryFn: () => programConfigurationsApi.getAll(true),
  })

  const sectionOptions = useMemo(
    () =>
      programs.flatMap((p) =>
        p.carriers.flatMap((c) =>
          c.linesOfBusiness.map((l) => ({
            id: l.id,
            label: `${p.name} › ${c.carrierName} › ${l.lineOfBusinessLabel || LOB_LABELS[l.lineOfBusiness] || l.lineOfBusiness}`,
          })),
        ),
      ),
    [programs],
  )

  const close = () => { setForm(null); setEditingId(null) }

  const save = useMutation({
    mutationFn: (data: BinderCapacityLimitUpsert) =>
      editingId ? binderCapacityApi.updateLimit(editingId, data) : binderCapacityApi.createLimit(data),
    onSuccess: () => {
      toast.success(editingId ? 'Capacity limit updated' : 'Capacity limit added')
      qc.invalidateQueries({ queryKey: QUERY_KEY })
      close()
    },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Save failed')),
  })

  const remove = useMutation({
    mutationFn: (id: string) => binderCapacityApi.deleteLimit(id),
    onSuccess: () => { toast.success('Capacity limit removed'); qc.invalidateQueries({ queryKey: QUERY_KEY }) },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Delete failed')),
  })

  const startEdit = (l: BinderCapacityUtilization) => {
    setEditingId(l.id)
    setForm({
      programCarrierLineOfBusinessId: l.programCarrierLineOfBusinessId,
      stateCode: l.stateCode,
      binderReference: l.binderReference,
      periodStart: l.periodStart,
      periodEnd: l.periodEnd,
      premiumLimit: l.premiumLimit,
      premiumBasis: l.premiumBasis,
      warnAtPercent: l.warnAtPercent,
      blockAtPercent: l.blockAtPercent,
      isActive: l.isActive,
      notes: l.notes,
    })
  }

  if (isLoading) return <LoadingSpinner />
  if (isError) return (
    <div className="p-6 space-y-5">
      <PageHeader title="Binder Capacity" />
      <ErrorState error={error} onRetry={refetch} />
    </div>
  )

  const canSave = !!form
    && !!form.programCarrierLineOfBusinessId
    && !!form.periodStart
    && !!form.periodEnd
    && form.premiumLimit > 0

  return (
    <div className="p-6 space-y-5">
      <PageHeader
        title="Binder Capacity"
        subtitle="Written premium against each binder's premium income limit. Binds past the referral point go to the authority approval queue."
        action={
          <button onClick={() => { setEditingId(null); setForm(emptyForm()) }} className="sd-btn primary">
            <Plus className="h-4 w-4" /> Add limit
          </button>
        }
      />

      {form && (
        <div className="admin-panel max-w-3xl p-5 space-y-4">
          <h3 className="admin-panel-title">{editingId ? 'Edit capacity limit' : 'Add capacity limit'}</h3>
          <div className="grid grid-cols-2 gap-3">
            <div className="col-span-2">
              <label className="sims-field-label">Binder section (program › carrier › line) *</label>
              <select
                className="sims-input"
                value={form.programCarrierLineOfBusinessId}
                onChange={(e) => setForm({ ...form, programCarrierLineOfBusinessId: e.target.value })}
              >
                <option value="">Choose…</option>
                {sectionOptions.map((o) => <option key={o.id} value={o.id}>{o.label}</option>)}
              </select>
            </div>
            <div>
              <label className="sims-field-label">Binder reference</label>
              <input
                className="sims-input"
                value={form.binderReference ?? ''}
                placeholder="e.g. UMR or section name"
                onChange={(e) => setForm({ ...form, binderReference: e.target.value || null })}
              />
            </div>
            <div>
              <label className="sims-field-label">State cap (blank = whole section)</label>
              <input
                className="sims-input"
                maxLength={2}
                value={form.stateCode ?? ''}
                placeholder="e.g. GA"
                onChange={(e) => setForm({ ...form, stateCode: e.target.value.toUpperCase() || null })}
              />
            </div>
            <div>
              <label className="sims-field-label">Period start *</label>
              <input type="date" className="sims-input" value={form.periodStart} onChange={(e) => setForm({ ...form, periodStart: e.target.value })} />
            </div>
            <div>
              <label className="sims-field-label">Period end *</label>
              <input type="date" className="sims-input" value={form.periodEnd} onChange={(e) => setForm({ ...form, periodEnd: e.target.value })} />
            </div>
            <div>
              <label className="sims-field-label">Premium limit *</label>
              <input
                type="number"
                min={0}
                step="1"
                className="sims-input"
                value={form.premiumLimit || ''}
                onChange={(e) => setForm({ ...form, premiumLimit: Number(e.target.value) })}
              />
            </div>
            <div>
              <label className="sims-field-label">Premium basis</label>
              <select
                className="sims-input"
                value={form.premiumBasis}
                onChange={(e) => setForm({ ...form, premiumBasis: e.target.value as BinderCapacityLimitUpsert['premiumBasis'] })}
              >
                <option value="Gross">Gross written premium</option>
                <option value="NetOfCommission">Net of carrier commission</option>
              </select>
            </div>
            <div>
              <label className="sims-field-label">Warn at (% of limit)</label>
              <input type="number" min={1} className="sims-input" value={form.warnAtPercent} onChange={(e) => setForm({ ...form, warnAtPercent: Number(e.target.value) })} />
            </div>
            <div>
              <label className="sims-field-label">Refer to authority over (% of limit)</label>
              <input type="number" min={1} className="sims-input" value={form.blockAtPercent} onChange={(e) => setForm({ ...form, blockAtPercent: Number(e.target.value) })} />
            </div>
            <div className="col-span-2">
              <label className="sims-field-label">Notes</label>
              <textarea className="sims-input" rows={2} value={form.notes ?? ''} onChange={(e) => setForm({ ...form, notes: e.target.value || null })} />
            </div>
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
              Active
            </label>
          </div>
          <div className="flex gap-2">
            <button disabled={!canSave || save.isPending} onClick={() => form && save.mutate(form)} className="sd-btn primary">
              {save.isPending ? 'Saving…' : 'Save'}
            </button>
            <button onClick={close} className="sd-btn outline">Cancel</button>
          </div>
        </div>
      )}

      {limits.length === 0 ? (
        <div className="admin-empty">
          No binder capacity limits yet. Add one per binder section (and per state where the binder caps a state) so binds warn before the limit is reached.
        </div>
      ) : (
        <div className="admin-panel">
          <table className="sd-table">
            <thead>
              <tr>
                <th>Binder section</th>
                <th>Period</th>
                <th className="text-right">Limit</th>
                <th className="text-right">Written</th>
                <th className="text-right">Remaining</th>
                <th>Utilization</th>
                <th>Status</th>
                <th />
              </tr>
            </thead>
            <tbody className="divide-y">
              {limits.map((l) => (
                <tr key={l.id} style={l.isActive ? undefined : { opacity: 0.55 }}>
                  <td className="primary-cell">
                    <div>{l.binderReference ?? `${l.carrierName} ${LOB_LABELS[l.lineOfBusiness] ?? l.lineOfBusiness}`}{l.stateCode ? ` · ${l.stateCode}` : ''}</div>
                    <div className="text-[11px]" style={{ color: 'var(--ink-3)' }}>
                      {l.programName} › {l.carrierName} › {LOB_LABELS[l.lineOfBusiness] ?? l.lineOfBusiness}
                      {l.premiumBasis === 'NetOfCommission' ? ' · net of commission' : ' · gross'}
                      {l.isActive ? '' : ' · inactive'}
                    </div>
                  </td>
                  <td className="whitespace-nowrap">{formatDate(l.periodStart)} – {formatDate(l.periodEnd)}</td>
                  <td className="text-right">{formatCurrency(l.premiumLimit, { cents: false })}</td>
                  <td className="text-right">
                    {formatCurrency(l.writtenPremium, { cents: false })}
                    <div className="text-[11px]" style={{ color: 'var(--ink-3)' }}>{l.policyCount} {l.policyCount === 1 ? 'policy' : 'policies'}</div>
                  </td>
                  <td className="text-right">{formatCurrency(l.remainingPremium, { cents: false })}</td>
                  <td><UtilizationBar limit={l} /></td>
                  <td><CapacityStatusPill status={l.status} /></td>
                  <td className="text-right whitespace-nowrap">
                    <button onClick={() => startEdit(l)} className="admin-icon-action" aria-label="Edit limit"><Pencil className="h-3.5 w-3.5" /></button>
                    <button
                      onClick={() => { if (confirm('Remove this capacity limit?')) remove.mutate(l.id) }}
                      className="admin-icon-action danger ml-1"
                      aria-label="Remove limit"
                    >
                      <Trash2 className="h-3.5 w-3.5" />
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  )
}
