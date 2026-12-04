import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { Plus, Edit2 } from 'lucide-react'
import { toast } from 'sonner'
import { feesApi } from '@/api/fees.api'
import { PageHeader } from '@/components/common/PageHeader'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { ErrorState } from '@/components/common/ErrorState'
import { getApiErrorMessage } from '@/lib/apiError'
import { PAYEE_TYPES, PAYEE_TYPE_LABELS, type PayeeOption, type PayeeType } from '@/types/fee.types'

interface FormState { name: string; payeeType: PayeeType; externalReference: string; isActive: boolean }
const EMPTY: FormState = { name: '', payeeType: 'TaxFilingService', externalReference: '', isActive: true }

const typeLabel = (payeeType: string) => PAYEE_TYPE_LABELS[payeeType as PayeeType] ?? payeeType

export function PayeesAdminPage() {
  const qc = useQueryClient()
  const [editing, setEditing] = useState<number | null>(null)
  const [form, setForm] = useState<FormState>(EMPTY)
  const [showForm, setShowForm] = useState(false)

  const { data: payees = [], isLoading, isError, error, refetch } = useQuery({
    queryKey: ['admin', 'payees', 'all'],
    queryFn: () => feesApi.getPayees(true),
  })

  const { mutate: save, isPending: saving } = useMutation({
    mutationFn: () => {
      const data = { name: form.name, payeeType: form.payeeType, externalReference: form.externalReference || null, isActive: form.isActive }
      return editing ? feesApi.updatePayee(editing, data) : feesApi.createPayee(data)
    },
    onSuccess: () => {
      toast.success(editing ? 'Payee updated' : 'Payee added')
      qc.invalidateQueries({ queryKey: ['admin', 'payees'] })
      qc.invalidateQueries({ queryKey: ['admin', 'fees', 'payees'] })
      closeForm()
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Save failed')),
  })

  function openEdit(p: PayeeOption) {
    setForm({
      name: p.name,
      payeeType: p.payeeType as PayeeType,
      externalReference: p.externalReference ?? '',
      isActive: p.isActive ?? true,
    })
    setEditing(p.id)
    setShowForm(true)
  }

  function closeForm() {
    setShowForm(false); setEditing(null); setForm(EMPTY)
  }

  if (isLoading) return <LoadingSpinner />
  if (isError) return (
    <div className="p-6 space-y-5">
      <PageHeader title="Payees" />
      <ErrorState error={error} onRetry={refetch} />
    </div>
  )

  return (
    <div className="p-6 space-y-5">
      <PageHeader
        title="Payees"
        subtitle="Parties SIMS sends policy money to: tax and filing offices, brokers, premium finance companies and fee vendors. Ordinary business vendors stay in the accounting system."
        action={
          <button onClick={() => { setEditing(null); setForm(EMPTY); setShowForm(true) }} className="sd-btn primary">
            <Plus className="h-4 w-4" /> Add Payee
          </button>
        }
      />

      {showForm && (
        <div className="admin-panel max-w-xl p-5 space-y-4">
          <h3 className="admin-panel-title">{editing ? 'Edit Payee' : 'Add Payee'}</h3>
          <div className="grid grid-cols-2 gap-4">
            <div className="col-span-2">
              <label className="sims-field-label">Name *</label>
              <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} placeholder="e.g. Texas Surplus Lines Stamping Office" className="sims-input" />
            </div>
            <div>
              <label className="sims-field-label">Type *</label>
              <select value={form.payeeType} onChange={(e) => setForm({ ...form, payeeType: e.target.value as PayeeType })} className="sims-select">
                {PAYEE_TYPES.map((t) => <option key={t} value={t}>{PAYEE_TYPE_LABELS[t]}</option>)}
              </select>
            </div>
            <div>
              <label className="sims-field-label">External Reference</label>
              <input value={form.externalReference} onChange={(e) => setForm({ ...form, externalReference: e.target.value })} placeholder="e.g. accounting contact name" className="sims-input" />
            </div>
            {editing && (
              <div className="flex items-center gap-2">
                <input type="checkbox" id="payee-active" checked={form.isActive} onChange={(e) => setForm({ ...form, isActive: e.target.checked })} />
                <label htmlFor="payee-active" className="text-sm" style={{ color: 'var(--ink-2)' }}>Active</label>
              </div>
            )}
          </div>
          {editing && !form.isActive && (
            <p className="text-xs" style={{ color: 'var(--ink-3)' }}>
              Inactive payees can't be picked on new fee versions or brokerage setups. Payables already created for them stay in Disbursements.
            </p>
          )}
          <div className="flex gap-2">
            <button disabled={saving || !form.name.trim()} onClick={() => save()} className="sd-btn primary">Save</button>
            <button onClick={closeForm} className="sd-btn outline">Cancel</button>
          </div>
        </div>
      )}

      <div className="admin-panel">
        {payees.length === 0 ? (
          <div className="admin-empty m-4">
            No payees yet. Add one here, then pick it on a fee version ("Payable to Third Party / Vendor") or an intermediary brokerage setup.
          </div>
        ) : (
          <table className="sd-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Type</th>
                <th>External Reference</th>
                <th>Status</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {payees.map((p) => (
                <tr key={p.id}>
                  <td className="primary-cell">{p.name}</td>
                  <td>{typeLabel(p.payeeType)}</td>
                  <td>{p.externalReference ?? '—'}</td>
                  <td><span className={`sd-pill ${p.isActive ? 'good' : 'expired'}`}>{p.isActive ? 'Active' : 'Inactive'}</span></td>
                  <td>
                    <div className="flex justify-end">
                      <button onClick={() => openEdit(p)} className="admin-icon-action" aria-label={`Edit ${p.name}`}><Edit2 className="h-4 w-4" /></button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}
