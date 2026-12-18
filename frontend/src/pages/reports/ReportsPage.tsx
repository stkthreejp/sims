import { Link, useSearchParams, useNavigate } from 'react-router-dom'
import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { usePermissions } from '@/hooks/usePermissions'
import { getApiErrorMessage } from '@/lib/apiError'
import { ErrorState } from '@/components/common/ErrorState'
import { todayLocal, formatCurrency } from '@/lib/utils'
import { StatusBadge } from '@/components/common/StatusBadge'
import { LOB_LABELS } from '@/types/quote.types'
import {
  getTrustReconciliation,
  getCarrierPayableAging,
  getSlTaxAging,
  getBrokerArAging,
  getCommissionSummary,
  getInvoiceTotalsByPolicyTransaction,
  getInvoiceTotalsByProgram,
  getPostBindFollowUp,
  getLicenseExpirations,
  getOpenSubjectivities,
  getManagerQueue,
  getUnassignedProgramCleanup,
  getAuthorityApprovalActivity,
  getDeclineReasonReport,
  getClearanceOverrideReport,
  getRenewalsUpcoming,
  getBoundByPeriod,
  getHitRatioByCarrier,
  getWrittenPremium,
  getSubmissionPipeline,
  getUwWorkload,
} from '@/api/reports.api'
import type {
  TrustReconciliation,
  PayableAging,
  BrokerArAging,
  CommissionSummary,
  InvoiceTotalsByPolicyTransaction,
  InvoiceTotalsByProgram,
  PostBindFollowUp,
  LicenseExpirationRow,
  OpenSubjectivityRow,
  ManagerQueue,
  UnassignedProgramCleanup,
  AuthorityApprovalActivity,
  DeclineReasonReport,
  ClearanceOverrideReport,
  AgingBucket,
  AgingRow,
  BrokerArRow,
  RenewalsUpcoming,
  BoundByPeriod,
  HitRatioByCarrier,
  WrittenPremium,
  SubmissionPipeline,
  UwWorkload,
} from '@/types/report.types'

// ── Helpers ────────────────────────────────────────────────────────────────

function fmtMonth(year: number, month: number) {
  return new Date(year, month - 1).toLocaleString('en-US', { month: 'short', year: 'numeric' })
}

function fmtDate(value?: string | null) {
  if (!value) return '-'
  return new Date(`${value}T00:00:00`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
}

function fmtDateTime(value?: string | null) {
  if (!value) return '-'
  return new Date(value).toLocaleString('en-US', { month: 'short', day: 'numeric', year: 'numeric', hour: 'numeric', minute: '2-digit' })
}

const MONTH_NAMES = ['Jan','Feb','Mar','Apr','May','Jun','Jul','Aug','Sep','Oct','Nov','Dec']

// ── Shared Components ───────────────────────────────────────────────────────

function KpiCard({ label, value, sub, highlight }: {
  label: string; value: string; sub?: string; highlight?: 'good' | 'warn' | 'bad'
}) {
  const bg = highlight === 'good' ? 'var(--green-soft, #f0fdf4)'
           : highlight === 'warn' ? 'var(--yellow-soft, #fefce8)'
           : highlight === 'bad'  ? 'var(--red-soft, #fef2f2)'
           : 'var(--surface-2, #f8f9fa)'
  return (
    <div style={{ background: bg, border: '1px solid var(--line)', borderRadius: 'var(--r-md)', padding: '14px 18px', minWidth: 160 }}>
      <div style={{ fontSize: 11, fontWeight: 600, letterSpacing: '.05em', textTransform: 'uppercase', color: 'var(--ink-3)', marginBottom: 6 }}>{label}</div>
      <div style={{ fontSize: 20, fontWeight: 700, color: 'var(--ink)' }}>{value}</div>
      {sub && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 3 }}>{sub}</div>}
    </div>
  )
}

function AgingTable({ summary, rows, colLabel }: { summary: AgingBucket; rows: (AgingRow | BrokerArRow)[]; colLabel: string }) {
  const cols = ['Current (0–30)', '31–60', '61–90', '90+', 'Total']
  return (
    <div style={{ overflowX: 'auto' }}>
      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
        <thead>
          <tr style={{ borderBottom: '1px solid var(--line)' }}>
            <th style={thStyle}>{colLabel}</th>
            {cols.map(c => <th key={c} style={{ ...thStyle, textAlign: 'right' }}>{c}</th>)}
          </tr>
        </thead>
        <tbody>
          <tr style={{ background: 'var(--surface-2, #f8f9fa)', fontWeight: 600 }}>
            <td style={tdStyle}>Total</td>
            <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(summary.current)}</td>
            <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(summary.days31to60)}</td>
            <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(summary.days61to90)}</td>
            <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(summary.over90)}</td>
            <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(summary.total)}</td>
          </tr>
          {rows.map((r, i) => {
            const name = 'payeeName' in r ? r.payeeName : r.agentName
            return (
              <tr key={i} style={{ borderBottom: '1px solid var(--line)' }}>
                <td style={tdStyle}>{name}</td>
                <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.current)}</td>
                <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.days31to60)}</td>
                <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.days61to90)}</td>
                <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.over90)}</td>
                <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(r.total)}</td>
              </tr>
            )
          })}
          {rows.length === 0 && (
            <tr><td colSpan={6} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No open items</td></tr>
          )}
        </tbody>
      </table>
    </div>
  )
}

const thStyle: React.CSSProperties = { padding: '8px 12px', textAlign: 'left', fontWeight: 600, fontSize: 11, color: 'var(--ink-3)', whiteSpace: 'nowrap' }
const tdStyle: React.CSSProperties = { padding: '7px 12px', color: 'var(--ink)' }

function ReportShell({ title, children, isLoading, error }: {
  title: string; children: React.ReactNode; isLoading?: boolean; error?: Error | null
}) {
  const status = (error as any)?.response?.status
  const errorTitle = status === 403
    ? 'You do not have access to this report.'
    : error ? getApiErrorMessage(error, "This report didn't load. Please try again.") : undefined
  return (
    <div style={{ padding: '24px 28px', maxWidth: 1100 }}>
      <h2 style={{ fontSize: 16, fontWeight: 700, color: 'var(--ink)', margin: '0 0 20px' }}>{title}</h2>
      {isLoading && <div style={{ color: 'var(--ink-4)', fontSize: 13 }}>Loading…</div>}
      {error && <ErrorState title={errorTitle} />}
      {!isLoading && !error && children}
    </div>
  )
}

// ── Report: Trust Reconciliation ────────────────────────────────────────────

function TrustReconciliationReport() {
  const { data, isLoading, error } = useQuery<TrustReconciliation>({
    queryKey: ['report', 'trust-reconciliation'],
    queryFn: () => getTrustReconciliation(),
  })

  const diff = data?.reconcilingDifference ?? 0
  const diffHighlight = Math.abs(diff) < 0.01 ? 'good' : Math.abs(diff) < 100 ? 'warn' : 'bad'

  return (
    <ReportShell title="Trust Account Reconciliation" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Trust Balance" value={formatCurrency(data.trustBalance)} sub={`As of ${data.asOf}`} />
            <KpiCard label="Open Invoices (AR)" value={formatCurrency(data.openInvoices)} />
            <KpiCard label="Unapplied Receipts" value={formatCurrency(data.unappliedReceipts)} />
            <KpiCard
              label="Reconciling Difference"
              value={formatCurrency(diff)}
              sub={Math.abs(diff) < 0.01 ? 'Reconciled' : diff > 0 ? 'Trust excess' : 'Trust shortage'}
              highlight={diffHighlight}
            />
          </div>

          <h3 style={sectionHead}>Recent Activity (30 days)</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Date', 'Source', 'Memo', 'Debit', 'Credit', 'Balance'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Date' || h === 'Source' || h === 'Memo' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.recentActivity.map((t, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>{t.effectiveDate}</td>
                    <td style={tdStyle}>{t.sourceType}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{t.memo ?? '—'}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{t.debit ? formatCurrency(t.debit) : '—'}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{t.credit ? formatCurrency(t.credit) : '—'}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(t.runningBalance)}</td>
                  </tr>
                ))}
                {data.recentActivity.length === 0 && (
                  <tr><td colSpan={6} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No activity in last 30 days</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Carrier Payable Aging ───────────────────────────────────────────

function CarrierPayableAgingReport() {
  const { data, isLoading, error } = useQuery<PayableAging>({
    queryKey: ['report', 'carrier-payable-aging'],
    queryFn: getCarrierPayableAging,
  })

  return (
    <ReportShell title="Carrier Payable Aging" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Current (0–30)" value={formatCurrency(data.summary.current)} />
            <KpiCard label="31–60 Days" value={formatCurrency(data.summary.days31to60)} highlight={data.summary.days31to60 > 0 ? 'warn' : undefined} />
            <KpiCard label="61–90 Days" value={formatCurrency(data.summary.days61to90)} highlight={data.summary.days61to90 > 0 ? 'warn' : undefined} />
            <KpiCard label="Over 90" value={formatCurrency(data.summary.over90)} highlight={data.summary.over90 > 0 ? 'bad' : undefined} />
            <KpiCard label="Total Outstanding" value={formatCurrency(data.summary.total)} />
          </div>
          <AgingTable summary={data.summary} rows={data.rows} colLabel="Carrier" />
        </>
      )}
    </ReportShell>
  )
}

// ── Report: SL Tax Payable Aging ────────────────────────────────────────────

function SlTaxAgingReport() {
  const { data, isLoading, error } = useQuery<PayableAging>({
    queryKey: ['report', 'sl-tax-aging'],
    queryFn: getSlTaxAging,
  })

  return (
    <ReportShell title="SL Tax & Fee Payable Aging" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Current (0–30)" value={formatCurrency(data.summary.current)} />
            <KpiCard label="31–60 Days" value={formatCurrency(data.summary.days31to60)} highlight={data.summary.days31to60 > 0 ? 'warn' : undefined} />
            <KpiCard label="61–90 Days" value={formatCurrency(data.summary.days61to90)} highlight={data.summary.days61to90 > 0 ? 'warn' : undefined} />
            <KpiCard label="Over 90" value={formatCurrency(data.summary.over90)} highlight={data.summary.over90 > 0 ? 'bad' : undefined} />
            <KpiCard label="Total Outstanding" value={formatCurrency(data.summary.total)} />
          </div>
          <AgingTable summary={data.summary} rows={data.rows} colLabel="Payee" />
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Broker AR Aging ─────────────────────────────────────────────────

function BrokerArAgingReport() {
  const { data, isLoading, error } = useQuery<BrokerArAging>({
    queryKey: ['report', 'broker-ar-aging'],
    queryFn: getBrokerArAging,
  })

  return (
    <ReportShell title="Broker AR Aging" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Current (0–30)" value={formatCurrency(data.summary.current)} />
            <KpiCard label="31–60 Days" value={formatCurrency(data.summary.days31to60)} highlight={data.summary.days31to60 > 0 ? 'warn' : undefined} />
            <KpiCard label="61–90 Days" value={formatCurrency(data.summary.days61to90)} highlight={data.summary.days61to90 > 0 ? 'warn' : undefined} />
            <KpiCard label="Over 90" value={formatCurrency(data.summary.over90)} highlight={data.summary.over90 > 0 ? 'bad' : undefined} />
            <KpiCard label="Total Outstanding" value={formatCurrency(data.summary.total)} />
          </div>
          <AgingTable summary={data.summary} rows={data.rows} colLabel="Agent / Broker" />
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Commission Summary ──────────────────────────────────────────────

function CommissionSummaryReport() {
  const { data, isLoading, error } = useQuery<CommissionSummary>({
    queryKey: ['report', 'commission-summary'],
    queryFn: () => getCommissionSummary(12),
  })

  return (
    <ReportShell title="Commission Earned vs. Received (12 Months)" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Total Earned" value={formatCurrency(data.totalEarned)} />
            <KpiCard label="Agent Paid Out" value={formatCurrency(data.totalAgentPaid)} />
            <KpiCard label="Net Retained (SMM)" value={formatCurrency(data.totalNetRetained)} />
            <KpiCard label="Cash Received" value={formatCurrency(data.totalCashReceived)} />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Month', 'Invoices', 'Earned', 'Agent Paid', 'Net Retained', 'Cash Received'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Month' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {[...data.periods].reverse().map((p, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>{fmtMonth(p.year, p.month)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{p.invoiceCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(p.earned)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(p.agentPaid)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(p.netRetained)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(p.cashReceived)}</td>
                  </tr>
                ))}
                {data.periods.length === 0 && (
                  <tr><td colSpan={6} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No invoice data</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Coming Soon ─────────────────────────────────────────────────────

function InvoiceTotalsByPolicyTransactionReport() {
  const { data, isLoading, error } = useQuery<InvoiceTotalsByPolicyTransaction>({
    queryKey: ['report', 'invoice-totals-by-policy-transaction'],
    queryFn: getInvoiceTotalsByPolicyTransaction,
  })

  const totalAmount = data?.rows.reduce((sum, row) => sum + row.totalAmount, 0) ?? 0
  const totalInvoices = data?.rows.reduce((sum, row) => sum + row.invoiceCount, 0) ?? 0

  return (
    <ReportShell title="Invoice Totals by Policy Transaction" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Transactions" value={data.rows.length.toLocaleString()} />
            <KpiCard label="Invoices" value={totalInvoices.toLocaleString()} />
            <KpiCard label="Total Amount" value={formatCurrency(totalAmount)} />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Transaction', 'Type', 'Version', 'Invoices', 'Gross Premium', 'Fees', 'Total'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: ['Transaction', 'Type', 'Version'].includes(h) ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map(row => (
                  <tr key={row.policyTransactionId ?? 'unlinked'} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>{row.policyTransactionNumber}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{row.policyTransactionType ?? '-'}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{row.policyVersionNumber ? `v${row.policyVersionNumber}` : '-'}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{row.invoiceCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.grossPremium)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.totalFees)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(row.totalAmount)}</td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={7} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No invoice data</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function InvoiceTotalsByProgramReport() {
  const [params, setParams] = useSearchParams()
  const selectedProgramId = params.get('programId') ?? ''
  const { data, isLoading, error } = useQuery<InvoiceTotalsByProgram>({
    queryKey: ['report', 'invoice-totals-by-program', selectedProgramId || null],
    queryFn: () => getInvoiceTotalsByProgram(selectedProgramId || null),
  })

  const totalAmount = data?.rows.reduce((sum, row) => sum + row.totalAmount, 0) ?? 0
  const totalNetRetained = data?.rows.reduce((sum, row) => sum + row.netRetained, 0) ?? 0
  const totalInvoices = data?.rows.reduce((sum, row) => sum + row.invoiceCount, 0) ?? 0

  function selectProgram(programId: string) {
    const next = new URLSearchParams(params)
    if (programId) next.set('programId', programId)
    else next.delete('programId')
    setParams(next)
  }

  return (
    <ReportShell title="Invoice Totals by Program" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: 16 }}>
            <label style={{ display: 'flex', alignItems: 'center', gap: 8, fontSize: 12.5, color: 'var(--ink-3)' }}>
              Program
              <select
                value={selectedProgramId}
                onChange={(e) => selectProgram(e.target.value)}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '6px 9px', minWidth: 180, color: 'var(--ink)', background: 'var(--surface)' }}
              >
                <option value="">All programs</option>
                {(data.availablePrograms ?? []).map(program => (
                  <option key={program.id} value={program.id}>{program.name}</option>
                ))}
              </select>
            </label>
          </div>

          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Programs" value={data.rows.length.toLocaleString()} />
            <KpiCard label="Invoices" value={totalInvoices.toLocaleString()} />
            <KpiCard label="Total Amount" value={formatCurrency(totalAmount)} />
            <KpiCard label="Net Retained" value={formatCurrency(totalNetRetained)} />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Program', 'Invoices', 'Gross Premium', 'Fees', 'Total', 'Commission', 'Agent Paid', 'Net Retained'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Program' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map(row => (
                  <tr key={row.programId ?? 'unassigned'} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>
                      <div style={{ fontWeight: 600 }}>{row.programName}</div>
                      {row.programCode && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.programCode}</div>}
                    </td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{row.invoiceCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.grossPremium)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.totalFees)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(row.totalAmount)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.commissionAmount)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(row.agentCommissionAmount)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(row.netRetained)}</td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No invoice data</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function ManagerQueueReport() {
  const [typeFilter, setTypeFilter] = useState('')
  const [slaFilter, setSlaFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<ManagerQueue>({
    queryKey: ['report', 'manager-queue'],
    queryFn: getManagerQueue,
  })

  const rows = data?.rows ?? []
  const filteredRows = rows.filter(row => {
    if (typeFilter && row.workType !== typeFilter) return false
    if (slaFilter && row.slaStatus !== slaFilter) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.title} ${row.detail} ${row.referenceNumber} ${row.insuredName ?? ''} ${row.ownerName ?? ''} ${row.priority} ${row.workType}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })
  const hasFilters = typeFilter || slaFilter || search
  const overdueCount = filteredRows.filter(row => row.slaStatus === 'Overdue').length

  return (
    <ReportShell title="Manager Queue" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Visible Items" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="Referrals" value={data.pendingReferralCount.toLocaleString()} highlight={data.pendingReferralCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Authority" value={data.pendingAuthorityApprovalCount.toLocaleString()} highlight={data.pendingAuthorityApprovalCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Post-Bind" value={data.postBindFollowUpCount.toLocaleString()} highlight={data.postBindFollowUpCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Overdue" value={overdueCount.toLocaleString()} highlight={overdueCount > 0 ? 'bad' : undefined} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search queue..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)} style={filterStyle}>
              <option value="">All work</option>
              <option value="Referral">Referrals</option>
              <option value="AuthorityApproval">Authority approvals</option>
              <option value="PostBind">Post-bind follow-up</option>
            </select>
            <select value={slaFilter} onChange={(e) => setSlaFilter(e.target.value)} style={filterStyle}>
              <option value="">All SLA</option>
              <option value="Overdue">Overdue</option>
              <option value="DueToday">Due today</option>
              <option value="DueSoon">Due soon</option>
              <option value="OnTrack">On track</option>
            </select>
            {hasFilters && (
              <button
                onClick={() => { setTypeFilter(''); setSlaFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Work', 'Reference', 'Insured', 'Owner', 'Opened', 'Due', 'SLA', 'Detail'].map(h => (
                    <th key={h} style={thStyle}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={`${row.workType}-${row.id}`} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}>
                      <WorkTypeBadge type={row.workType} />
                      <div style={{ fontWeight: 600, marginTop: 6 }}>{row.title}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.priority}</div>
                    </td>
                    <td style={tdStyle}>
                      <Link to={row.actionUrl} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.referenceNumber || 'Open'}
                      </Link>
                    </td>
                    <td style={tdStyle}>{row.insuredName ?? '-'}</td>
                    <td style={tdStyle}>{row.ownerName ?? 'Unassigned'}</td>
                    <td style={tdStyle}>
                      <div>{new Date(row.createdAt).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.daysOpen}d open</div>
                    </td>
                    <td style={tdStyle}>{fmtDate(row.dueDate)}</td>
                    <td style={tdStyle}><SlaBadge status={row.slaStatus} /></td>
                    <td style={{ ...tdStyle, minWidth: 260, color: 'var(--ink-3)' }}>{row.detail || '-'}</td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No manager queue items</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function AuthorityApprovalActivityReport() {
  const [statusFilter, setStatusFilter] = useState('')
  const [overrideFilter, setOverrideFilter] = useState('')
  const [programFilter, setProgramFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<AuthorityApprovalActivity>({
    queryKey: ['report', 'authority-approvals'],
    queryFn: getAuthorityApprovalActivity,
  })

  const rows = data?.rows ?? []
  const programs = Array.from(
    new Map(rows.filter(row => row.programId).map(row => [row.programId!, row.programName ?? 'Unassigned'])).entries()
  ).sort((a, b) => a[1].localeCompare(b[1]))
  const filteredRows = rows.filter(row => {
    if (statusFilter && row.status !== statusFilter) return false
    if (overrideFilter === 'override' && !row.isOverride) return false
    if (overrideFilter === 'standard' && row.isOverride) return false
    if (programFilter && row.programId !== programFilter) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.actionLabel} ${row.approvalType} ${row.reason} ${row.referenceNumber} ${row.insuredName ?? ''} ${row.programName ?? ''} ${row.programCode ?? ''} ${row.lineOfBusiness ?? ''} ${row.state ?? ''} ${row.requestedByName ?? ''} ${row.ownerName ?? ''} ${row.decisionByName ?? ''}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })
  const hasFilters = statusFilter || overrideFilter || programFilter || search

  return (
    <ReportShell title="Authority Approvals" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Visible Items" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="Pending" value={data.pendingCount.toLocaleString()} highlight={data.pendingCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Overdue" value={data.overduePendingCount.toLocaleString()} highlight={data.overduePendingCount > 0 ? 'bad' : undefined} />
            <KpiCard label="Overrides" value={data.overrideCount.toLocaleString()} highlight={data.overrideCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Avg Decision" value={data.averageDecisionHours == null ? '-' : `${data.averageDecisionHours}h`} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search approvals..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={statusFilter} onChange={(e) => setStatusFilter(e.target.value)} style={filterStyle}>
              <option value="">All status</option>
              <option value="Pending">Pending</option>
              <option value="Approved">Approved</option>
              <option value="Declined">Declined</option>
              <option value="Cancelled">Cancelled</option>
            </select>
            <select value={overrideFilter} onChange={(e) => setOverrideFilter(e.target.value)} style={filterStyle}>
              <option value="">All approvals</option>
              <option value="override">Overrides</option>
              <option value="standard">Standard</option>
            </select>
            <select value={programFilter} onChange={(e) => setProgramFilter(e.target.value)} style={filterStyle}>
              <option value="">All programs</option>
              {programs.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
            </select>
            {hasFilters && (
              <button
                onClick={() => { setStatusFilter(''); setOverrideFilter(''); setProgramFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Action', 'Reference', 'Insured', 'Program', 'Requested', 'Owner', 'Due', 'Decision', 'SLA', 'Reason'].map(h => (
                    <th key={h} style={thStyle}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={row.id} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}>
                      <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
                        <StatusBadge status={row.status} variant={approvalStatusVariant(row.status)} />
                        {row.isOverride && <OverrideBadge />}
                      </div>
                      <div style={{ fontWeight: 600, marginTop: 6 }}>{row.actionLabel}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.approvalType}</div>
                    </td>
                    <td style={tdStyle}>
                      <Link to={row.actionUrl} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.referenceNumber || row.targetType}
                      </Link>
                    </td>
                    <td style={tdStyle}>{row.insuredName ?? '-'}</td>
                    <td style={tdStyle}>
                      <div>{row.programName ?? 'Unassigned'}</div>
                      {row.programCode && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.programCode}</div>}
                      {(row.lineOfBusiness || row.state) && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{[row.lineOfBusiness, row.state].filter(Boolean).join(' / ')}</div>}
                    </td>
                    <td style={tdStyle}>
                      <div>{fmtDateTime(row.requestedAt)}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.requestedByName ?? 'Unknown'}</div>
                    </td>
                    <td style={tdStyle}>{row.ownerName ?? 'Unassigned'}</td>
                    <td style={tdStyle}>
                      <div>{fmtDateTime(row.dueAt)}</div>
                      {row.hoursUntilDue != null && (
                        <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>
                          {row.hoursUntilDue < 0 ? `${Math.abs(row.hoursUntilDue)}h late` : `${row.hoursUntilDue}h left`}
                        </div>
                      )}
                    </td>
                    <td style={tdStyle}>
                      <div>{fmtDateTime(row.decisionAt)}</div>
                      {row.decisionHours != null && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.decisionHours}h turnaround</div>}
                      {row.decisionByName && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.decisionByName}</div>}
                    </td>
                    <td style={tdStyle}><SlaBadge status={row.slaStatus} /></td>
                    <td style={{ ...tdStyle, minWidth: 260, color: 'var(--ink-3)' }}>{row.reason || '-'}</td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={10} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No authority approval items</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function DeclineReasonReportView() {
  const [reasonFilter, setReasonFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<DeclineReasonReport>({
    queryKey: ['report', 'decline-reasons'],
    queryFn: getDeclineReasonReport,
  })

  const rows = data?.rows ?? []
  const filteredRows = rows.filter(row => {
    if (reasonFilter && row.reason !== reasonFilter) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.quoteNumber} ${row.submissionNumber} ${row.insuredName} ${row.carrierName} ${row.programName ?? ''} ${row.lineOfBusiness} ${row.state ?? ''} ${row.reason}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })
  const hasFilters = reasonFilter || search

  return (
    <ReportShell title="Decline Reasons" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Visible Declines" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="With Reason" value={data.withReasonCount.toLocaleString()} />
            <KpiCard label="Unspecified" value={data.unspecifiedCount.toLocaleString()} highlight={data.unspecifiedCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Reason Buckets" value={data.reasons.length.toLocaleString()} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search declined quotes..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={reasonFilter} onChange={(e) => setReasonFilter(e.target.value)} style={filterStyle}>
              <option value="">All reasons</option>
              {data.reasons.map(reason => (
                <option key={reason.reason} value={reason.reason}>{reason.reason}</option>
              ))}
            </select>
            {hasFilters && (
              <button
                onClick={() => { setReasonFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <h3 style={sectionHead}>Reason Summary</h3>
          <div style={{ overflowX: 'auto', marginBottom: 24 }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Reason', 'Count', 'Share'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Reason' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.reasons.map(reason => (
                  <tr key={reason.reason} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>{reason.reason}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{reason.count}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{Math.round(reason.share * 100)}%</td>
                  </tr>
                ))}
                {data.reasons.length === 0 && (
                  <tr><td colSpan={3} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No decline reasons</td></tr>
                )}
              </tbody>
            </table>
          </div>

          <h3 style={sectionHead}>Declined Quotes</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Quote', 'Submission', 'Insured', 'Program', 'Carrier / LOB', 'State', 'Declined', 'Reason'].map(h => (
                    <th key={h} style={thStyle}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={row.quoteId} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}>
                      <Link to={row.actionUrl} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.quoteNumber}
                      </Link>
                    </td>
                    <td style={tdStyle}>{row.submissionNumber}</td>
                    <td style={tdStyle}>{row.insuredName}</td>
                    <td style={tdStyle}>
                      <div>{row.programName ?? 'Unassigned'}</div>
                      {row.programCode && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.programCode}</div>}
                    </td>
                    <td style={tdStyle}>
                      <div>{row.carrierName}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.lineOfBusiness}</div>
                    </td>
                    <td style={tdStyle}>{row.state ?? '-'}</td>
                    <td style={tdStyle}>{fmtDateTime(row.declinedAt)}</td>
                    <td style={{ ...tdStyle, minWidth: 260, color: row.reason === 'Unspecified' ? 'var(--danger)' : 'var(--ink-3)' }}>{row.reason}</td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No declined quotes</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function ClearanceOverrideReportView() {
  const [checkFilter, setCheckFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<ClearanceOverrideReport>({
    queryKey: ['report', 'clearance-overrides'],
    queryFn: getClearanceOverrideReport,
  })

  const rows = data?.rows ?? []
  const filteredRows = rows.filter(row => {
    if (checkFilter && row.checkType !== checkFilter) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.submissionNumber} ${row.insuredName} ${row.programName ?? ''} ${row.lineOfBusiness ?? ''} ${row.state ?? ''} ${row.checkType} ${row.matchedRecordLabel ?? ''} ${row.overrideReason} ${row.overriddenByName ?? ''}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })
  const hasFilters = checkFilter || search

  return (
    <ReportShell title="Clearance Overrides" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Visible Overrides" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="Blocked Checks" value={data.blockedOverrideCount.toLocaleString()} highlight={data.blockedOverrideCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Warning Checks" value={data.warningOverrideCount.toLocaleString()} />
            <KpiCard label="Check Types" value={data.checkTypes.length.toLocaleString()} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search overrides..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={checkFilter} onChange={(e) => setCheckFilter(e.target.value)} style={filterStyle}>
              <option value="">All checks</option>
              {data.checkTypes.map(check => (
                <option key={check.checkType} value={check.checkType}>{check.checkType}</option>
              ))}
            </select>
            {hasFilters && (
              <button
                onClick={() => { setCheckFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <h3 style={sectionHead}>Check Summary</h3>
          <div style={{ overflowX: 'auto', marginBottom: 24 }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Check', 'Overrides'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Check' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.checkTypes.map(check => (
                  <tr key={check.checkType} style={{ borderBottom: '1px solid var(--line)' }}>
                    <td style={tdStyle}>{check.checkType}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{check.count}</td>
                  </tr>
                ))}
                {data.checkTypes.length === 0 && (
                  <tr><td colSpan={2} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No clearance overrides</td></tr>
                )}
              </tbody>
            </table>
          </div>

          <h3 style={sectionHead}>Override Details</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Submission', 'Insured', 'Program', 'LOB / State', 'Check', 'Matched', 'Overridden', 'Reason'].map(h => (
                    <th key={h} style={thStyle}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={row.id} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}>
                      <Link to={row.actionUrl} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.submissionNumber}
                      </Link>
                    </td>
                    <td style={tdStyle}>{row.insuredName}</td>
                    <td style={tdStyle}>
                      <div>{row.programName ?? 'Unassigned'}</div>
                      {row.programCode && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.programCode}</div>}
                    </td>
                    <td style={tdStyle}>
                      <div>{row.lineOfBusiness ?? '-'}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.state ?? '-'}</div>
                    </td>
                    <td style={tdStyle}>
                      <div style={{ fontWeight: 600 }}>{row.checkType}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.status}</div>
                    </td>
                    <td style={tdStyle}>{row.matchedRecordLabel ?? '-'}</td>
                    <td style={tdStyle}>
                      <div>{fmtDateTime(row.overriddenAt)}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.overriddenByName ?? 'Unknown'}</div>
                    </td>
                    <td style={{ ...tdStyle, minWidth: 280 }}>
                      <div>{row.overrideReason || '-'}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 4 }}>{row.explanation}</div>
                    </td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No clearance overrides</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function UnassignedProgramCleanupReport() {
  const [typeFilter, setTypeFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<UnassignedProgramCleanup>({
    queryKey: ['report', 'unassigned-program-cleanup'],
    queryFn: getUnassignedProgramCleanup,
  })

  const rows = data?.rows ?? []
  const filteredRows = rows.filter(row => {
    if (typeFilter && row.recordType !== typeFilter) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.referenceNumber} ${row.insuredName} ${row.carrierName} ${row.lineOfBusiness} ${row.state ?? ''} ${row.status}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })
  const hasFilters = typeFilter || search

  return (
    <ReportShell title="Unassigned Program Cleanup" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Visible Items" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="Open Quotes" value={data.openQuoteCount.toLocaleString()} highlight={data.openQuoteCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Active Policies" value={data.activePolicyCount.toLocaleString()} highlight={data.activePolicyCount > 0 ? 'warn' : undefined} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search records..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)} style={filterStyle}>
              <option value="">All records</option>
              <option value="Quote">Quotes</option>
              <option value="Policy">Policies</option>
            </select>
            {hasFilters && (
              <button
                onClick={() => { setTypeFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Type', 'Reference', 'Insured', 'Carrier / LOB', 'State', 'Status', 'Effective', 'Expiration'].map(h => (
                    <th key={h} style={thStyle}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={`${row.recordType}-${row.id}`} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}><WorkTypeBadge type={row.recordType} /></td>
                    <td style={tdStyle}>
                      <Link to={row.actionUrl} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.referenceNumber || 'Open'}
                      </Link>
                    </td>
                    <td style={tdStyle}>{row.insuredName || '-'}</td>
                    <td style={tdStyle}>
                      <div>{row.carrierName}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.lineOfBusiness}</div>
                    </td>
                    <td style={tdStyle}>{row.state ?? '-'}</td>
                    <td style={tdStyle}>{row.status}</td>
                    <td style={tdStyle}>{fmtDate(row.effectiveDate)}</td>
                    <td style={tdStyle}>{fmtDate(row.expirationDate)}</td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No unassigned program items</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

function PostBindFollowUpReport() {
  const [ownerFilter, setOwnerFilter] = useState('')
  const [slaFilter, setSlaFilter] = useState('')
  const [dueFilter, setDueFilter] = useState('')
  const [search, setSearch] = useState('')
  const { data, isLoading, error } = useQuery<PostBindFollowUp>({
    queryKey: ['report', 'post-bind-follow-up'],
    queryFn: getPostBindFollowUp,
  })

  const rows = data?.rows ?? []
  const owners = Array.from(
    new Map(rows.filter(row => row.ownerId).map(row => [row.ownerId!, row.ownerName ?? 'Unassigned'])).entries()
  ).sort((a, b) => a[1].localeCompare(b[1]))
  const filteredRows = rows.filter(row => {
    if (ownerFilter && row.ownerId !== ownerFilter) return false
    if (slaFilter && row.slaStatus !== slaFilter) return false
    if (dueFilter === 'overdue' && row.daysUntilDue >= 0) return false
    if (dueFilter === 'next7' && (row.daysUntilDue < 0 || row.daysUntilDue > 7)) return false
    if (dueFilter === 'later' && row.daysUntilDue <= 7) return false
    if (search) {
      const query = search.toLowerCase()
      const target = `${row.policyNumber} ${row.insuredName} ${row.programName ?? ''} ${row.carrierName} ${row.lineOfBusiness} ${row.state ?? ''} ${row.ownerName ?? ''} ${row.openRequiredItems.join(' ')}`.toLowerCase()
      if (!target.includes(query)) return false
    }
    return true
  })

  const openItems = filteredRows.reduce((sum, row) => sum + row.openRequiredItemCount, 0)
  const oldestAge = filteredRows.reduce((max, row) => Math.max(max, row.daysSinceBind), 0)
  const hasFilters = ownerFilter || slaFilter || dueFilter || search

  return (
    <ReportShell title="Post-Bind Follow-Up" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Policies" value={filteredRows.length.toLocaleString()} sub={`${rows.length.toLocaleString()} total`} />
            <KpiCard label="Open Items" value={openItems.toLocaleString()} highlight={openItems > 0 ? 'warn' : undefined} />
            <KpiCard label="Oldest Bind Age" value={`${oldestAge} days`} highlight={oldestAge > 14 ? 'bad' : oldestAge > 7 ? 'warn' : undefined} />
          </div>

          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginBottom: 16 }}>
            <input
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              placeholder="Search policies, insureds, items..."
              style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', minWidth: 240, fontSize: 12.5, color: 'var(--ink)', background: 'var(--surface)' }}
            />
            <select value={ownerFilter} onChange={(e) => setOwnerFilter(e.target.value)} style={filterStyle}>
              <option value="">All owners</option>
              {owners.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
            </select>
            <select value={slaFilter} onChange={(e) => setSlaFilter(e.target.value)} style={filterStyle}>
              <option value="">All SLA</option>
              <option value="Overdue">Overdue</option>
              <option value="DueToday">Due today</option>
              <option value="DueSoon">Due soon</option>
              <option value="OnTrack">On track</option>
            </select>
            <select value={dueFilter} onChange={(e) => setDueFilter(e.target.value)} style={filterStyle}>
              <option value="">All due dates</option>
              <option value="overdue">Overdue</option>
              <option value="next7">Next 7 days</option>
              <option value="later">Later</option>
            </select>
            {hasFilters && (
              <button
                onClick={() => { setOwnerFilter(''); setSlaFilter(''); setDueFilter(''); setSearch('') }}
                style={{ border: '1px solid var(--line)', borderRadius: 'var(--r-sm)', padding: '7px 10px', fontSize: 12.5, color: 'var(--ink-3)', background: 'var(--surface)', cursor: 'pointer' }}
              >
                Clear filters
              </button>
            )}
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Policy', 'Insured', 'Owner', 'Program', 'Carrier / LOB', 'State', 'Bound', 'Due', 'SLA', 'Open Items'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Age' ? 'right' : 'left' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {filteredRows.map(row => (
                  <tr key={row.policyId} style={{ borderBottom: '1px solid var(--line)', verticalAlign: 'top' }}>
                    <td style={tdStyle}>
                      <Link to={`/policies/${row.policyId}`} style={{ color: 'var(--accent-ink)', fontWeight: 600, textDecoration: 'none' }}>
                        {row.policyNumber}
                      </Link>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.daysSinceBind}d since bind</div>
                    </td>
                    <td style={tdStyle}>{row.insuredName || '-'}</td>
                    <td style={tdStyle}>{row.ownerName ?? 'Unassigned'}</td>
                    <td style={tdStyle}>
                      <div>{row.programName ?? 'Unassigned'}</div>
                      {row.programCode && <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.programCode}</div>}
                    </td>
                    <td style={tdStyle}>
                      <div>{row.carrierName}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.lineOfBusiness}</div>
                    </td>
                    <td style={tdStyle}>{row.state ?? '-'}</td>
                    <td style={tdStyle}>{fmtDate(row.boundDate)}</td>
                    <td style={tdStyle}>
                      <div>{fmtDate(row.dueDate)}</div>
                      <div style={{ fontSize: 11, color: 'var(--ink-4)', marginTop: 2 }}>{row.daysUntilDue < 0 ? `${Math.abs(row.daysUntilDue)}d late` : row.daysUntilDue === 0 ? 'Today' : `${row.daysUntilDue}d left`}</div>
                    </td>
                    <td style={tdStyle}>
                      <SlaBadge status={row.slaStatus} />
                    </td>
                    <td style={{ ...tdStyle, minWidth: 220 }}>
                      <div style={{ fontWeight: 600, marginBottom: 4 }}>{row.openRequiredItemCount} required</div>
                      {row.openRequiredItems.map(item => (
                        <div key={item} style={{ color: 'var(--ink-3)', marginBottom: 2 }}>{item}</div>
                      ))}
                    </td>
                  </tr>
                ))}
                {filteredRows.length === 0 && (
                  <tr><td colSpan={10} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center' }}>No post-bind follow-up items</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

const filterStyle: React.CSSProperties = {
  border: '1px solid var(--line)',
  borderRadius: 'var(--r-sm)',
  padding: '7px 9px',
  minWidth: 140,
  fontSize: 12.5,
  color: 'var(--ink)',
  background: 'var(--surface)',
}

function SlaBadge({ status }: { status: string }) {
  const label = status === 'DueToday' ? 'Due today' : status === 'DueSoon' ? 'Due soon' : status === 'OnTrack' ? 'On track' : status
  const bg = status === 'Overdue' ? 'var(--red-soft, #fef2f2)' : status === 'DueToday' || status === 'DueSoon' ? 'var(--yellow-soft, #fefce8)' : 'var(--green-soft, #f0fdf4)'
  const color = status === 'Overdue' ? 'var(--danger)' : status === 'DueToday' || status === 'DueSoon' ? '#8a5a00' : 'var(--good-fg)'
  return (
    <span style={{ display: 'inline-flex', alignItems: 'center', borderRadius: 'var(--r-sm)', padding: '3px 7px', fontSize: 11, fontWeight: 700, background: bg, color }}>
      {label}
    </span>
  )
}

function WorkTypeBadge({ type }: { type: string }) {
  const label = type === 'AuthorityApproval' ? 'Authority' : type === 'PostBind' ? 'Post-bind' : type
  const bg = type === 'AuthorityApproval' ? 'var(--yellow-soft, #fefce8)' : type === 'Referral' ? 'var(--red-soft, #fef2f2)' : 'var(--green-soft, #f0fdf4)'
  const color = type === 'AuthorityApproval' ? '#8a5a00' : type === 'Referral' ? 'var(--danger)' : 'var(--good-fg)'
  return (
    <span style={{ display: 'inline-flex', alignItems: 'center', borderRadius: 'var(--r-sm)', padding: '3px 7px', fontSize: 11, fontWeight: 700, background: bg, color }}>
      {label}
    </span>
  )
}

// Approval status → nearest shared .sd-pill variant, preserving the prior colors
// (Pending≈warn, Declined/Cancelled≈danger, else≈good) (audit X15).
function approvalStatusVariant(status: string): string {
  if (status === 'Pending') return 'expiring'
  if (status === 'Declined' || status === 'Cancelled') return 'declined'
  return 'good'
}

function OverrideBadge() {
  return (
    <span style={{ display: 'inline-flex', alignItems: 'center', borderRadius: 'var(--r-sm)', padding: '3px 7px', fontSize: 11, fontWeight: 700, background: 'var(--surface-2, #f8f9fa)', color: 'var(--ink-3)' }}>
      Override
    </span>
  )
}

// ── Helpers (production reports) ────────────────────────────────────────────

function lobLabel(lob: string) {
  return (LOB_LABELS as Record<string, string>)[lob] ?? lob
}

function DateRangeFilter({ dateFrom, dateTo, onFrom, onTo }: {
  dateFrom: string; dateTo: string
  onFrom: (v: string) => void; onTo: (v: string) => void
}) {
  return (
    <div style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 24, flexWrap: 'wrap' }}>
      <label style={{ fontSize: 12, color: 'var(--ink-3)', display: 'flex', alignItems: 'center', gap: 6 }}>
        From <input type="date" value={dateFrom} onChange={e => onFrom(e.target.value)} className="sd-input" style={{ fontSize: 12, padding: '3px 8px', width: 140 }} />
      </label>
      <label style={{ fontSize: 12, color: 'var(--ink-3)', display: 'flex', alignItems: 'center', gap: 6 }}>
        To <input type="date" value={dateTo} onChange={e => onTo(e.target.value)} className="sd-input" style={{ fontSize: 12, padding: '3px 8px', width: 140 }} />
      </label>
    </div>
  )
}

// ── Report: Renewals Upcoming ────────────────────────────────────────────────

function RenewalsUpcomingReport() {
  const [daysAhead, setDaysAhead] = useState(90)
  const { data, isLoading, error } = useQuery<RenewalsUpcoming>({
    queryKey: ['report', 'renewals-upcoming', daysAhead],
    queryFn: () => getRenewalsUpcoming(daysAhead),
  })

  const renewalStarted = data?.rows.filter(r => r.hasRenewalSubmission).length ?? 0

  return (
    <ReportShell title="Renewals Upcoming" isLoading={isLoading} error={error as Error}>
      <div style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 24 }}>
        <span style={{ fontSize: 12, color: 'var(--ink-3)' }}>Expiring within</span>
        {[30, 60, 90, 120, 180, 365].map(d => (
          <button key={d} onClick={() => setDaysAhead(d)} style={{
            padding: '3px 10px', fontSize: 12, borderRadius: 'var(--r-sm)', border: '1px solid var(--line)',
            background: daysAhead === d ? 'var(--accent-soft)' : 'var(--surface)',
            color: daysAhead === d ? 'var(--accent-ink)' : 'var(--ink-3)',
            cursor: 'pointer', fontWeight: daysAhead === d ? 600 : 400,
          }}>{d}d</button>
        ))}
      </div>

      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Expiring" value={data.totalCount.toLocaleString()} sub={`Next ${data.daysAhead} days`} />
            <KpiCard label="Renewal Started" value={renewalStarted.toLocaleString()} highlight={renewalStarted === data.totalCount ? 'good' : data.totalCount > 0 ? 'warn' : undefined} />
            <KpiCard label="Not Yet Started" value={(data.totalCount - renewalStarted).toLocaleString()} highlight={data.totalCount - renewalStarted > 0 ? 'warn' : 'good'} />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Policy #', 'Insured', 'Agent', 'Program', 'Carrier', 'LOB', 'Eff Date', 'Exp Date', 'Days', 'Premium', 'Renewal'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: ['Premium', 'Days'].includes(h) ? 'right' : 'left' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map(r => (
                  <tr key={r.policyId} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}><Link to={`/policies/${r.policyId}`} style={{ color: 'var(--accent-ink)', fontWeight: 600 }}>{r.policyNumber}</Link></td>
                    <td style={tdStyle}>{r.insuredName}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{r.agentName ?? '—'}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{r.programCode ?? '—'}</td>
                    <td style={tdStyle}>{r.carrierName}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{lobLabel(r.lineOfBusiness)}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{fmtDate(r.effectiveDate)}</td>
                    <td style={tdStyle}>{fmtDate(r.expirationDate)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.daysUntilExpiry <= 30 ? 'var(--bad-fg)' : r.daysUntilExpiry <= 60 ? 'var(--warn-fg)' : 'var(--ink-3)' }}>{r.daysUntilExpiry}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(r.premiumAmount)}</td>
                    <td style={{ ...tdStyle, color: r.hasRenewalSubmission ? 'var(--good-fg)' : 'var(--ink-4)' }}>{r.hasRenewalSubmission ? 'Started' : '—'}</td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={11} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No policies expiring in this window</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Open Subjectivities (WS13a) ─────────────────────────────────────

function OpenSubjectivitiesReport() {
  const { data = [], isLoading, error } = useQuery<OpenSubjectivityRow[]>({
    queryKey: ['report', 'open-subjectivities'],
    queryFn: getOpenSubjectivities,
  })
  const overdue = data.filter(r => (r.daysOverdue ?? 0) > 0).length

  return (
    <ReportShell title="Open Subjectivities" isLoading={isLoading} error={error as Error}>
      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
        <KpiCard label="Open" value={data.length.toLocaleString()} sub="On active policies" />
        <KpiCard label="Overdue" value={overdue.toLocaleString()} highlight={overdue > 0 ? 'warn' : 'good'} />
      </div>
      <div style={{ overflowX: 'auto' }}>
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
          <thead>
            <tr style={{ borderBottom: '1px solid var(--line)' }}>
              {['Policy #', 'Insured', 'Agent', 'Subjectivity', 'Due', 'Days Overdue'].map(h => (
                <th key={h} style={{ ...thStyle, textAlign: h === 'Days Overdue' ? 'right' : 'left' }}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {data.map(r => (
              <tr key={r.subjectivityId} style={{ borderBottom: '1px solid var(--line-2)' }}>
                <td style={tdStyle}><Link to={`/policies/${r.policyId}`} style={{ color: 'var(--accent-ink)', fontWeight: 600 }}>{r.policyNumber}</Link></td>
                <td style={tdStyle}>{r.insuredName}</td>
                <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{r.agentName ?? '—'}</td>
                <td style={tdStyle}>{r.text}{r.required ? <span style={{ color: 'var(--warn-fg)', fontWeight: 600 }}> (Required)</span> : null}</td>
                <td style={tdStyle}>{r.dueDate ? fmtDate(r.dueDate) : '—'}</td>
                <td style={{ ...tdStyle, textAlign: 'right', color: (r.daysOverdue ?? 0) > 0 ? 'var(--bad-fg)' : 'var(--ink-4)' }}>{r.daysOverdue ?? '—'}</td>
              </tr>
            ))}
            {data.length === 0 && (
              <tr><td colSpan={6} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No open subjectivities</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </ReportShell>
  )
}

// ── Report: License Expirations (WS13) ──────────────────────────────────────

function LicenseExpirationsReport() {
  const [withinDays, setWithinDays] = useState(60)
  const { data = [], isLoading, error } = useQuery<LicenseExpirationRow[]>({
    queryKey: ['report', 'license-expirations', withinDays],
    queryFn: () => getLicenseExpirations(withinDays),
  })
  const expired = data.filter(r => r.status === 'Expired').length

  return (
    <ReportShell title="License Expirations" isLoading={isLoading} error={error as Error}>
      <div style={{ display: 'flex', gap: 10, alignItems: 'center', marginBottom: 24 }}>
        <span style={{ fontSize: 12, color: 'var(--ink-3)' }}>Expired or expiring within</span>
        {[30, 60, 90, 180].map(d => (
          <button key={d} onClick={() => setWithinDays(d)} style={{
            padding: '3px 10px', fontSize: 12, borderRadius: 'var(--r-sm)', border: '1px solid var(--line)',
            background: withinDays === d ? 'var(--accent-soft)' : 'var(--surface)',
            color: withinDays === d ? 'var(--accent-ink)' : 'var(--ink-3)',
            cursor: 'pointer', fontWeight: withinDays === d ? 600 : 400,
          }}>{d}d</button>
        ))}
      </div>
      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
        <KpiCard label="Expired" value={expired.toLocaleString()} sub="Agents with an expired license for a state can't bind there" highlight={expired > 0 ? 'warn' : 'good'} />
        <KpiCard label="Expiring Soon" value={(data.length - expired).toLocaleString()} sub={`Next ${withinDays} days`} />
      </div>
      <div style={{ overflowX: 'auto' }}>
        <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
          <thead>
            <tr style={{ borderBottom: '1px solid var(--line)' }}>
              {['Holder', 'Source', 'Type', 'State', 'Number / Carrier', 'Expires', 'Days'].map(h => (
                <th key={h} style={{ ...thStyle, textAlign: h === 'Days' ? 'right' : 'left' }}>{h}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {data.map(r => (
              <tr key={`${r.source}-${r.ownerId}-${r.licenseType}-${r.licenseState}-${r.expirationDate}`} style={{ borderBottom: '1px solid var(--line-2)' }}>
                <td style={tdStyle}>
                  {r.source === 'Agent'
                    ? <Link to={`/agents/${r.ownerId}`} style={{ color: 'var(--accent-ink)', fontWeight: 600 }}>{r.holderName}</Link>
                    : <Link to="/admin/company-licenses" style={{ color: 'var(--accent-ink)', fontWeight: 600 }}>{r.holderName}</Link>}
                </td>
                <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{r.source}</td>
                <td style={tdStyle}>{r.licenseType}</td>
                <td style={tdStyle}>{r.licenseState ?? '—'}</td>
                <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{r.licenseNumber ?? '—'}</td>
                <td style={tdStyle}>{fmtDate(r.expirationDate)}</td>
                <td style={{ ...tdStyle, textAlign: 'right', color: r.daysUntilExpiration < 0 ? 'var(--bad-fg)' : 'var(--warn-fg)' }}>{r.daysUntilExpiration}</td>
              </tr>
            ))}
            {data.length === 0 && (
              <tr><td colSpan={7} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>Nothing expired or expiring in this window</td></tr>
            )}
          </tbody>
        </table>
      </div>
    </ReportShell>
  )
}

// ── Report: Bound by Period ──────────────────────────────────────────────────

function BoundByPeriodReport() {
  const thisYear = new Date().getFullYear()
  const [dateFrom, setDateFrom] = useState(`${thisYear}-01-01`)
  const [dateTo, setDateTo] = useState(todayLocal())

  const { data, isLoading, error } = useQuery<BoundByPeriod>({
    queryKey: ['report', 'bound-by-period', dateFrom, dateTo],
    queryFn: () => getBoundByPeriod(dateFrom, dateTo),
  })

  return (
    <ReportShell title="Bound by Period" isLoading={isLoading} error={error as Error}>
      <DateRangeFilter dateFrom={dateFrom} dateTo={dateTo} onFrom={setDateFrom} onTo={setDateTo} />

      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Policies Bound" value={data.totalPolicies.toLocaleString()} />
            <KpiCard label="Gross Premium" value={formatCurrency(data.totalGrossPremium)} />
          </div>

          <h3 style={{ ...sectionHead, marginBottom: 12 }}>By Month</h3>
          <div style={{ overflowX: 'auto', marginBottom: 32 }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Month', 'Policies', 'Gross Premium', 'Total Premium'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Month' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {[...data.periods].reverse().map((p, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}>{fmtMonth(p.year, p.month)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{p.policyCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(p.grossPremium)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(p.totalPremium)}</td>
                  </tr>
                ))}
                {data.periods.length === 0 && (
                  <tr><td colSpan={4} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No policies bound in this period</td></tr>
                )}
              </tbody>
            </table>
          </div>

          <h3 style={{ ...sectionHead, marginBottom: 12 }}>By Program / Carrier / LOB</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Program', 'Carrier', 'LOB', 'Policies', 'Gross Premium', 'Total Premium'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: ['Policies', 'Gross Premium', 'Total Premium'].includes(h) ? 'right' : 'left' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.breakdown.map((r, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}>{r.programCode ?? 'Unassigned'}</td>
                    <td style={tdStyle}>{r.carrierName}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{lobLabel(r.lineOfBusiness)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.policyCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.grossPremium)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(r.totalPremium)}</td>
                  </tr>
                ))}
                {data.breakdown.length === 0 && (
                  <tr><td colSpan={6} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No data</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Hit Ratio by Carrier ─────────────────────────────────────────────

function HitRatioByCarrierReport() {
  const thisYear = new Date().getFullYear()
  const [dateFrom, setDateFrom] = useState(`${thisYear}-01-01`)
  const [dateTo, setDateTo] = useState(todayLocal())

  const { data, isLoading, error } = useQuery<HitRatioByCarrier>({
    queryKey: ['report', 'hit-ratio-by-carrier', dateFrom, dateTo],
    queryFn: () => getHitRatioByCarrier(dateFrom, dateTo),
  })

  const hitHighlight = (ratio: number) => ratio >= 40 ? 'good' : ratio >= 20 ? 'warn' : ratio > 0 ? 'bad' : undefined

  return (
    <ReportShell title="Hit Ratio by Carrier" isLoading={isLoading} error={error as Error}>
      <DateRangeFilter dateFrom={dateFrom} dateTo={dateTo} onFrom={setDateFrom} onTo={setDateTo} />

      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Total Quotes" value={data.totalQuotes.toLocaleString()} />
            <KpiCard label="Bound" value={data.totalBound.toLocaleString()} />
            <KpiCard label="Overall Hit Ratio" value={`${data.overallHitRatio}%`} highlight={hitHighlight(data.overallHitRatio)} sub="Bound ÷ closed quotes" />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Carrier', 'Total', 'Bound', 'Declined', 'Expired', 'Open', 'Hit %'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Carrier' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map(r => (
                  <tr key={r.carrierId} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}>{r.carrierName}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.totalQuotes}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--good-fg)', fontWeight: 600 }}>{r.boundCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.declinedCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.expiredCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.openCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600, color: r.hitRatio >= 40 ? 'var(--good-fg)' : r.hitRatio >= 20 ? 'var(--warn-fg)' : r.hitRatio > 0 ? 'var(--bad-fg)' : 'var(--ink-4)' }}>
                      {r.hitRatio > 0 ? `${r.hitRatio}%` : '—'}
                    </td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={7} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No quote data for this period</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Written Premium ───────────────────────────────────────────────────

function WrittenPremiumReport() {
  const thisYear = new Date().getFullYear()
  const [dateFrom, setDateFrom] = useState(`${thisYear}-01-01`)
  const [dateTo, setDateTo] = useState(todayLocal())

  const { data, isLoading, error } = useQuery<WrittenPremium>({
    queryKey: ['report', 'written-premium', dateFrom, dateTo],
    queryFn: () => getWrittenPremium(dateFrom, dateTo),
  })

  return (
    <ReportShell title="Written Premium" isLoading={isLoading} error={error as Error}>
      <DateRangeFilter dateFrom={dateFrom} dateTo={dateTo} onFrom={setDateFrom} onTo={setDateTo} />

      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Policies Bound" value={data.totalPolicies.toLocaleString()} />
            <KpiCard label="Written Premium" value={formatCurrency(data.totalGrossPremium)} highlight="good" />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Program', 'Carrier', 'LOB', 'State', 'Policies', 'Gross Premium', 'Total w/ Fees'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: ['Policies', 'Gross Premium', 'Total w/ Fees'].includes(h) ? 'right' : 'left' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map((r, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}>{r.programCode ?? r.programName}</td>
                    <td style={tdStyle}>{r.carrierName}</td>
                    <td style={{ ...tdStyle, color: 'var(--ink-3)' }}>{lobLabel(r.lineOfBusiness)}</td>
                    <td style={{ ...tdStyle, fontFamily: 'var(--font-mono)', fontSize: 12 }}>{r.state}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.policyCount}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{formatCurrency(r.grossPremium)}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600 }}>{formatCurrency(r.totalPremium)}</td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={7} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No policies bound in this period</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: Submission Pipeline ───────────────────────────────────────────────

function SubmissionPipelineReport() {
  const thisYear = new Date().getFullYear()
  const [dateFrom, setDateFrom] = useState(`${thisYear}-01-01`)
  const [dateTo, setDateTo] = useState(todayLocal())

  const { data, isLoading, error } = useQuery<SubmissionPipeline>({
    queryKey: ['report', 'submission-pipeline', dateFrom, dateTo],
    queryFn: () => getSubmissionPipeline(dateFrom, dateTo),
  })

  return (
    <ReportShell title="Submission Pipeline" isLoading={isLoading} error={error as Error}>
      <DateRangeFilter dateFrom={dateFrom} dateTo={dateTo} onFrom={setDateFrom} onTo={setDateTo} />

      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Received" value={data.totalReceived.toLocaleString()} />
            <KpiCard label="Quoted" value={data.totalQuoted.toLocaleString()} sub={`${data.quoteRate}% of received`} />
            <KpiCard label="Bound" value={data.totalBound.toLocaleString()} highlight={data.bindRate >= 40 ? 'good' : data.bindRate >= 20 ? 'warn' : 'bad'} sub={`${data.bindRate}% of quoted`} />
            <KpiCard label="Declined" value={data.totalDeclined.toLocaleString()} />
            <KpiCard label="Open" value={data.totalOpen.toLocaleString()} />
            <KpiCard label="Overall Conversion" value={`${data.overallConversion}%`} highlight={data.overallConversion >= 20 ? 'good' : data.overallConversion >= 10 ? 'warn' : 'bad'} sub="Bound ÷ received" />
          </div>

          <h3 style={{ fontSize: 12, fontWeight: 700, letterSpacing: '.05em', textTransform: 'uppercase', color: 'var(--ink-3)', margin: '0 0 12px' }}>By Agent</h3>
          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Agent', 'Received', 'Quoted', 'Bound', 'Declined', 'Open', 'Quote %', 'Bind %'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Agent' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.byAgent.map((r, i) => (
                  <tr key={i} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={tdStyle}>{r.agentName}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.received}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.quoted}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontWeight: 600, color: 'var(--good-fg)' }}>{r.bound}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.declined}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: 'var(--ink-3)' }}>{r.open}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{r.quoteRate > 0 ? `${r.quoteRate}%` : '—'}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.bindRate >= 40 ? 'var(--good-fg)' : r.bindRate >= 20 ? 'var(--warn-fg)' : r.bindRate > 0 ? 'var(--bad-fg)' : 'var(--ink-4)', fontWeight: 600 }}>
                      {r.bindRate > 0 ? `${r.bindRate}%` : '—'}
                    </td>
                  </tr>
                ))}
                {data.byAgent.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No submissions in this period</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Report: UW Workload ───────────────────────────────────────────────────────

function UwWorkloadReport() {
  const { data, isLoading, error } = useQuery<UwWorkload>({
    queryKey: ['report', 'uw-workload'],
    queryFn: getUwWorkload,
  })

  return (
    <ReportShell title="UW Workload" isLoading={isLoading} error={error as Error}>
      {data && (
        <>
          <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 28 }}>
            <KpiCard label="Open Submissions" value={data.totalOpenSubmissions.toLocaleString()} />
            <KpiCard label="Pending Quotes" value={data.totalPendingQuotes.toLocaleString()} />
            <KpiCard label="Open Tasks" value={data.totalOpenTasks.toLocaleString()} highlight={data.totalOpenTasks > 20 ? 'warn' : undefined} />
            <KpiCard label="Pipeline Premium" value={formatCurrency(data.totalPipelinePremium)} highlight="good" />
          </div>

          <div style={{ overflowX: 'auto' }}>
            <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
              <thead>
                <tr style={{ borderBottom: '1px solid var(--line)' }}>
                  {['Underwriter', 'Open Subs', 'Pending Quotes', 'Open Tasks', 'Overdue', 'Referrals', 'Auth Approvals', 'Pipeline Premium'].map(h => (
                    <th key={h} style={{ ...thStyle, textAlign: h === 'Underwriter' ? 'left' : 'right' }}>{h}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {data.rows.map(r => (
                  <tr key={r.underwriterId} style={{ borderBottom: '1px solid var(--line-2)' }}>
                    <td style={{ ...tdStyle, fontWeight: 600 }}>{r.underwriterName}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{r.openSubmissions}</td>
                    <td style={{ ...tdStyle, textAlign: 'right' }}>{r.pendingQuotes}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.openTasks > 10 ? 'var(--warn-fg)' : 'inherit' }}>{r.openTasks}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.overdueTasks > 0 ? 'var(--bad-fg)' : 'var(--ink-4)', fontWeight: r.overdueTasks > 0 ? 600 : 400 }}>{r.overdueTasks}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.referralsPending > 0 ? 'var(--warn-fg)' : 'var(--ink-4)' }}>{r.referralsPending}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', color: r.authApprovalsPending > 0 ? 'var(--warn-fg)' : 'var(--ink-4)' }}>{r.authApprovalsPending}</td>
                    <td style={{ ...tdStyle, textAlign: 'right', fontVariantNumeric: 'tabular-nums' }}>{formatCurrency(r.pipelinePremium)}</td>
                  </tr>
                ))}
                {data.rows.length === 0 && (
                  <tr><td colSpan={8} style={{ ...tdStyle, color: 'var(--ink-4)', textAlign: 'center', padding: '24px' }}>No open submissions assigned to underwriters</td></tr>
                )}
              </tbody>
            </table>
          </div>
        </>
      )}
    </ReportShell>
  )
}

// ── Sidebar config ──────────────────────────────────────────────────────────

type ReportDef = { id: string; label: string; requires?: string; external?: string }
const REPORT_CATEGORIES: { label: string; reports: ReportDef[] }[] = [
  {
    label: 'Operations',
    reports: [
      { id: 'manager-queue', label: 'Manager Queue' },
      { id: 'authority-approvals', label: 'Authority Approvals' },
      { id: 'decline-reasons', label: 'Decline Reasons' },
      { id: 'clearance-overrides', label: 'Clearance Overrides' },
      { id: 'post-bind-follow-up', label: 'Post-Bind Follow-Up' },
      { id: 'open-subjectivities', label: 'Open Subjectivities' },
      { id: 'license-expirations', label: 'License Expirations' },
      { id: 'unassigned-program-cleanup', label: 'Unassigned Program Cleanup' },
    ],
  },
  {
    label: 'Accounting',
    reports: [
      { id: 'trust-reconciliation', label: 'Trust Reconciliation', requires: 'accounting' },
      { id: 'carrier-payable-aging', label: 'Carrier Payable Aging', requires: 'accounting' },
      { id: 'sl-tax-aging', label: 'SL Tax Payable Aging', requires: 'accounting' },
      { id: 'broker-ar-aging', label: 'Broker AR Aging', requires: 'accounting' },
      { id: 'commission-summary', label: 'Commission Summary', requires: 'accounting' },
      { id: 'invoice-totals-by-program', label: 'Invoice Totals by Program', requires: 'accounting' },
      { id: 'invoice-totals-by-transaction', label: 'Invoice Totals by Transaction', requires: 'accounting' },
      { id: 'bordereaux-workbench', label: 'Bordereaux Workbench', external: '/reports/bordereaux', requires: 'accountingAdmin' },
      { id: 'qb-sync-health', label: 'QB Sync Health', external: '/billing/sync-health', requires: 'billing' },
    ],
  },
  {
    label: 'Production',
    reports: [
      { id: 'written-premium', label: 'Written Premium' },
      { id: 'submission-pipeline', label: 'Submission Pipeline' },
      { id: 'uw-workload', label: 'UW Workload' },
      { id: 'renewals-upcoming', label: 'Renewals Upcoming' },
      { id: 'bound-by-period', label: 'Bound by Period' },
      { id: 'hit-ratio-by-carrier', label: 'Hit Ratio by Carrier' },
    ],
  },
]

// ── Page ────────────────────────────────────────────────────────────────────

const sectionHead: React.CSSProperties = {
  fontSize: 12,
  fontWeight: 700,
  letterSpacing: '.05em',
  textTransform: 'uppercase',
  color: 'var(--ink-3)',
  margin: '0 0 10px',
}

function renderReport(id: string) {
  switch (id) {
    case 'trust-reconciliation':   return <TrustReconciliationReport />
    case 'carrier-payable-aging':  return <CarrierPayableAgingReport />
    case 'sl-tax-aging':           return <SlTaxAgingReport />
    case 'broker-ar-aging':        return <BrokerArAgingReport />
    case 'commission-summary':     return <CommissionSummaryReport />
    case 'invoice-totals-by-program': return <InvoiceTotalsByProgramReport />
    case 'invoice-totals-by-transaction': return <InvoiceTotalsByPolicyTransactionReport />
    case 'manager-queue':          return <ManagerQueueReport />
    case 'authority-approvals':    return <AuthorityApprovalActivityReport />
    case 'decline-reasons':        return <DeclineReasonReportView />
    case 'clearance-overrides':    return <ClearanceOverrideReportView />
    case 'post-bind-follow-up':    return <PostBindFollowUpReport />
    case 'open-subjectivities':    return <OpenSubjectivitiesReport />
    case 'license-expirations':    return <LicenseExpirationsReport />
    case 'unassigned-program-cleanup': return <UnassignedProgramCleanupReport />
    case 'renewals-upcoming':        return <RenewalsUpcomingReport />
    case 'bound-by-period':          return <BoundByPeriodReport />
    case 'hit-ratio-by-carrier':     return <HitRatioByCarrierReport />
    case 'written-premium':          return <WrittenPremiumReport />
    case 'submission-pipeline':      return <SubmissionPipelineReport />
    case 'uw-workload':              return <UwWorkloadReport />
    default:                         return null
  }
}

export function ReportsPage() {
  const [params, setParams] = useSearchParams()
  const navigate = useNavigate()
  const { canManageAccounting, canAdminAccounting, canViewBilling } = usePermissions()

  function canSee(r: ReportDef) {
    if (r.requires === 'accounting') return canManageAccounting || canAdminAccounting
    if (r.requires === 'accountingAdmin') return canAdminAccounting
    if (r.requires === 'billing') return canViewBilling
    return true
  }

  // Keep Trust Reconciliation as the default for accounting viewers, but send a plain
  // reports-viewer without accounting to a production report instead (audit O18).
  const canSeeAccounting = canManageAccounting || canAdminAccounting
  const defaultReportId = canSeeAccounting ? 'trust-reconciliation' : 'written-premium'
  const requestedId = params.get('r')
  const requested = REPORT_CATEGORIES.flatMap((c) => c.reports).find((r) => r.id === requestedId)
  // Fall back to the default if the requested report is hidden for this viewer.
  const activeId = requested && !(requested as any).external && canSee(requested)
    ? requestedId!
    : defaultReportId

  function select(id: string, external?: string) {
    if (external) { navigate(external); return }
    setParams({ r: id })
  }

  return (
    <div style={{ display: 'flex', height: '100%', overflow: 'hidden' }}>
      {/* Left nav */}
      <aside style={{
        width: 200,
        flexShrink: 0,
        borderRight: '1px solid var(--line)',
        background: 'var(--surface)',
        overflowY: 'auto',
        padding: '16px 10px',
        display: 'flex',
        flexDirection: 'column',
        gap: 18,
      }}>
        {REPORT_CATEGORIES.map(cat => (
          <div key={cat.label}>
            <div style={sectionHead}>{cat.label}</div>
            {cat.reports.filter(canSee).map(r => (
              <button
                key={r.id}
                onClick={() => select(r.id, (r as any).external)}
                style={{
                  display: 'block',
                  width: '100%',
                  textAlign: 'left',
                  background: activeId === r.id ? 'var(--accent-soft)' : 'transparent',
                  color: activeId === r.id ? 'var(--accent-ink)' : 'var(--ink-3)',
                  border: 'none',
                  borderRadius: 'var(--r-sm)',
                  padding: '5px 10px',
                  fontSize: 12.5,
                  fontWeight: activeId === r.id ? 600 : 500,
                  cursor: 'pointer',
                  marginBottom: 1,
                }}
              >
                {r.label}
              </button>
            ))}
          </div>
        ))}
      </aside>

      {/* Main content */}
      <main style={{ flex: 1, overflowY: 'auto' }}>
        {(() => {
          const allReports = REPORT_CATEGORIES.flatMap(c => c.reports)
          const active = allReports.find(r => r.id === activeId)
          if (!active) return null
          if ((active as any).external) return null
          return renderReport(activeId)
        })()}
      </main>
    </div>
  )
}
