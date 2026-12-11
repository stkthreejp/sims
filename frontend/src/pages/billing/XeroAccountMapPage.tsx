import { useState } from 'react'
import { useQuery, useMutation, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle } from 'lucide-react'
import { toast } from 'sonner'
import {
  getXeroAccountMappings, getXeroChartOfAccounts, getXeroStatus, setXeroAccountMapping,
  type XeroAccountMapping, type XeroChartAccount,
} from '@/api/rollup.api'
import { PageHeader } from '@/components/common/PageHeader'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { ErrorState } from '@/components/common/ErrorState'
import { getApiErrorMessage } from '@/lib/apiError'
import { usePermissions } from '@/hooks/usePermissions'

// SIMS posts every ledger transaction to Xero as a manual journal. Each SIMS GL
// account must point at a Xero account code or that journal fails to sync.
// Cash (1100 Trust) should go to a clearing account, not the bank account the
// deposit is reconciled in, or the deposit is counted twice.

const CASH_CODES = new Set(['1100'])

function MappingRow({
  row, xeroAccounts, canEdit,
}: {
  row: XeroAccountMapping
  xeroAccounts: XeroChartAccount[] | null
  canEdit: boolean
}) {
  const qc = useQueryClient()
  const [manual, setManual] = useState(row.xeroAccountCode ?? '')
  const save = useMutation({
    mutationFn: (code: string | null) => setXeroAccountMapping(row.ledgerAccountId, code),
    onSuccess: (updated) => {
      qc.setQueryData<XeroAccountMapping[]>(['xero-mappings'], (old) =>
        old?.map((r) => (r.ledgerAccountId === updated.ledgerAccountId ? updated : r)))
      toast.success(`${row.internalCode} ${updated.xeroAccountCode ? `mapped to ${updated.xeroAccountCode}` : 'unmapped'}`)
    },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Could not save mapping')),
  })

  const selected = xeroAccounts?.find((a) => a.code === row.xeroAccountCode) ?? null
  const isBank = selected?.type === 'BANK'
  const unknownCode = xeroAccounts != null && row.xeroAccountCode != null && selected == null

  let control: React.ReactNode
  if (!canEdit) {
    control = <span style={{ fontFamily: 'var(--font-mono)' }}>{row.xeroAccountCode ?? '—'}</span>
  } else if (xeroAccounts) {
    control = (
      <select
        className="sims-select"
        value={row.xeroAccountCode ?? ''}
        disabled={save.isPending}
        onChange={(e) => save.mutate(e.target.value || null)}
        style={{ minWidth: 280 }}
      >
        <option value="">— Not mapped —</option>
        {unknownCode && <option value={row.xeroAccountCode!}>{row.xeroAccountCode} (not in Xero)</option>}
        {xeroAccounts.map((a) => (
          <option key={a.accountId} value={a.code}>
            {a.code} — {a.name} ({a.type})
          </option>
        ))}
      </select>
    )
  } else {
    control = (
      <form
        style={{ display: 'flex', gap: 6 }}
        onSubmit={(e) => { e.preventDefault(); save.mutate(manual.trim() || null) }}
      >
        <input
          className="sims-input"
          placeholder="Xero account code"
          value={manual}
          onChange={(e) => setManual(e.target.value)}
          style={{ width: 160, fontFamily: 'var(--font-mono)' }}
        />
        <button
          type="submit"
          className="sd-btn outline sm"
          disabled={save.isPending || manual.trim() === (row.xeroAccountCode ?? '')}
        >
          Save
        </button>
      </form>
    )
  }

  return (
    <tr>
      <td style={{ fontFamily: 'var(--font-mono)', color: 'var(--ink-3)' }}>{row.internalCode}</td>
      <td style={{ color: 'var(--ink)' }}>{row.label}</td>
      <td style={{ color: 'var(--ink-3)' }}>{row.accountType}</td>
      <td>
        {control}
        {isBank && (
          <div style={{ fontSize: 11.5, color: 'var(--bad-fg)', marginTop: 4 }}>
            This is a Xero bank account. Journals from SIMS plus the bank deposit would count the cash twice; use a clearing account.
          </div>
        )}
        {!isBank && CASH_CODES.has(row.internalCode) && !row.xeroAccountCode && (
          <div style={{ fontSize: 11.5, color: 'var(--ink-4)', marginTop: 4 }}>
            Map to a Xero clearing account that the bank deposit is reconciled against.
          </div>
        )}
      </td>
    </tr>
  )
}

export function XeroAccountMapPage() {
  const { canAdminAccounting } = usePermissions()

  const mappings = useQuery({ queryKey: ['xero-mappings'], queryFn: getXeroAccountMappings })
  const status = useQuery({ queryKey: ['xero-status'], queryFn: getXeroStatus })
  const connected = status.data?.connected === true
  const chart = useQuery({
    queryKey: ['xero-chart-of-accounts'],
    queryFn: getXeroChartOfAccounts,
    enabled: connected && canAdminAccounting,
    staleTime: 5 * 60_000,
  })

  // Manual journals post by account code; Xero accounts without a code can't be used.
  const xeroAccounts = chart.data
    ? chart.data
        .filter((a) => a.code && a.status !== 'ARCHIVED')
        .sort((a, b) => a.code.localeCompare(b.code, undefined, { numeric: true }))
    : null

  const rows = mappings.data ?? []
  const unmapped = rows.filter((r) => !r.xeroAccountCode).length

  return (
    <div className="p-6">
      <PageHeader
        title="Xero Account Map"
        subtitle="Which Xero account each SIMS GL account posts to when journals sync"
      />

      {!status.isLoading && !connected && (
        <div className="sd-card" style={{ padding: '12px 16px', marginBottom: 14, display: 'flex', gap: 10, alignItems: 'center' }}>
          <AlertTriangle size={16} style={{ color: 'var(--warn-fg)' }} />
          <span style={{ fontSize: 13, color: 'var(--ink-2)' }}>
            Xero isn't connected, so its account list can't be loaded. You can still type Xero account codes.
          </span>
        </div>
      )}
      {chart.isError && (
        <div className="sd-card" style={{ padding: '12px 16px', marginBottom: 14, fontSize: 13, color: 'var(--bad-fg)' }}>
          Couldn't load Xero's accounts: {getApiErrorMessage(chart.error)}. You can still type Xero account codes.
        </div>
      )}

      {mappings.isError ? (
        <ErrorState error={mappings.error} onRetry={mappings.refetch} />
      ) : mappings.isLoading || (connected && canAdminAccounting && chart.isLoading) ? (
        <div className="flex justify-center py-16"><LoadingSpinner /></div>
      ) : (
        <>
          <p style={{ fontSize: 13, color: unmapped > 0 ? 'var(--warn-fg)' : 'var(--ink-3)', margin: '0 0 10px' }}>
            {unmapped > 0
              ? `${unmapped} of ${rows.length} accounts are not mapped. Journals that use them won't sync to Xero.`
              : `All ${rows.length} accounts are mapped.`}
          </p>
          <div className="sd-card" style={{ overflow: 'hidden' }}>
            <table className="sd-table">
              <thead>
                <tr>
                  <th>SIMS Code</th>
                  <th>SIMS Account</th>
                  <th>Type</th>
                  <th>Xero Account</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <MappingRow
                    key={r.ledgerAccountId}
                    row={r}
                    xeroAccounts={xeroAccounts}
                    canEdit={canAdminAccounting}
                  />
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
    </div>
  )
}
