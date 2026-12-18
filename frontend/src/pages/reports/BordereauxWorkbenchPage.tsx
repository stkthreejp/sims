import { useEffect, useMemo, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, CheckCircle2, Download, FileSpreadsheet, Lock, RefreshCcw, Save, Search, Send, Undo2 } from 'lucide-react'
import { toast } from 'sonner'
import {
  createBordereauxPremiumRun,
  downloadBordereauxRunCsv,
  generateBordereauxExportPackage,
  getAccountCurrentDownloadUrl,
  getBordereauxPremiumPreview,
  getBordereauxProfiles,
  getBordereauxRun,
  getBordereauxRuns,
  getLondonBordereauxDownloadUrl,
  markBordereauxRunSubmitted,
  reconcileBordereauxRun,
  undoBordereauxRunSubmission,
} from '@/api/bordereaux.api'
import type {
  BordereauxPremiumPreview,
  BordereauxPremiumPreviewRow,
  BordereauxProfile,
  BordereauxRun,
  ReconcileBordereauxRunRequest,
} from '@/types/bordereaux.types'
import { getApiErrorMessage } from '@/lib/apiError'
import { formatCurrency } from '@/lib/utils'

function formatDate(value?: string | null) {
  if (!value) return '-'
  return new Date(`${value}T00:00:00`).toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
}

function currentMonthValue() {
  const now = new Date()
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`
}

function monthBounds(month: string) {
  const [yearText, monthText] = month.split('-')
  const year = Number(yearText)
  const monthIndex = Number(monthText) - 1
  const lastDay = new Date(year, monthIndex + 1, 0).getDate()
  return {
    periodStart: `${yearText}-${monthText}-01`,
    periodEnd: `${yearText}-${monthText}-${String(lastDay).padStart(2, '0')}`,
  }
}

function safeRows(run?: BordereauxRun | null): BordereauxPremiumPreviewRow[] {
  if (!run?.sourceRowsSnapshotJson) return []
  try {
    return JSON.parse(run.sourceRowsSnapshotJson) as BordereauxPremiumPreviewRow[]
  } catch {
    return []
  }
}

function summarizeRows(rows: BordereauxPremiumPreviewRow[]) {
  return rows.reduce(
    (sum, row) => ({
      rowCount: sum.rowCount + 1,
      grossPremium: sum.grossPremium + row.grossPremium,
      grossCommission: sum.grossCommission + row.grossCommission,
      fees: sum.fees + row.fees,
      netDueCarrier: sum.netDueCarrier + row.netDueCarrier,
    }),
    { rowCount: 0, grossPremium: 0, grossCommission: 0, fees: 0, netDueCarrier: 0 },
  )
}

const ERROR_CODES = new Set(['MISSING_POLICY_NUMBER', 'MISSING_INSURED_STATE'])

interface ValidationSummary {
  status?: string
  errors?: number
  warnings?: number
  missingPolicyNumberRows?: number
  missingInsuredStateRows?: number
  unissuedNewBusinessRows?: number
  zeroGrossPremiumRows?: number
  missingLondonLobSetupRows?: number
  missingSurplusLinesSetupRows?: number
  items?: Array<{
    code?: string
    policyNumber?: string
    transactionNumber?: string
    lineOfBusiness?: string
    insuredState?: string
    reportingDate?: string
    message?: string
  }>
}

function parseValidationSummary(run?: BordereauxRun | null): ValidationSummary | null {
  if (!run?.validationSummaryJson) return null
  try {
    return JSON.parse(run.validationSummaryJson) as ValidationSummary
  } catch {
    return null
  }
}

function profileLabel(profile: BordereauxProfile) {
  const scope = [profile.programName, profile.carrierName, profile.lineOfBusiness, profile.stateCode]
    .filter(Boolean)
    .join(' / ')
  return scope ? `${profile.name} (${scope})` : profile.name
}

function ValidationPanel({ run }: { run: BordereauxRun }) {
  const summary = parseValidationSummary(run)
  if (!summary) return null

  const errorCount = summary.errors ?? 0
  const warningCount = summary.warnings ?? 0
  const hasErrors = errorCount > 0
  const hasIssues = errorCount > 0 || warningCount > 0

  const errorItems = (summary.items ?? []).filter(item => ERROR_CODES.has(item.code ?? ''))
  const warningItems = (summary.items ?? []).filter(item => !ERROR_CODES.has(item.code ?? ''))

  const borderColor = hasErrors ? 'var(--danger-border)' : hasIssues ? '#f59e0b' : 'var(--good-border)'
  const bgColor = hasErrors ? 'var(--bad-bg)' : hasIssues ? 'var(--warn-bg)' : 'var(--good-bg)'
  const textColor = hasErrors ? '#991b1b' : hasIssues ? '#92400e' : 'var(--good-fg)'

  return (
    <div style={{ border: `1px solid ${borderColor}`, borderRadius: 8, background: bgColor, padding: 12, marginBottom: 12 }}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 8, color: textColor, fontSize: 13, fontWeight: 750 }}>
        {hasIssues ? <AlertTriangle size={15} /> : <CheckCircle2 size={15} />}
        {hasErrors
          ? `${errorCount} blocking error${errorCount === 1 ? '' : 's'} — resolve before exporting`
          : hasIssues
          ? `${warningCount} warning${warningCount === 1 ? '' : 's'} — review before submitting`
          : 'No issues recorded'}
      </div>
      {hasIssues && (
        <>
          <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginTop: 8, fontSize: 12 }}>
            {(summary.missingPolicyNumberRows ?? 0) > 0 && <span style={{ color: '#991b1b', fontWeight: 600 }}>Missing policy #: {summary.missingPolicyNumberRows}</span>}
            {(summary.missingInsuredStateRows ?? 0) > 0 && <span style={{ color: '#991b1b', fontWeight: 600 }}>Missing state: {summary.missingInsuredStateRows}</span>}
            {(summary.unissuedNewBusinessRows ?? 0) > 0 && <span style={{ color: '#92400e' }}>Unissued NB: {summary.unissuedNewBusinessRows}</span>}
            {(summary.zeroGrossPremiumRows ?? 0) > 0 && <span style={{ color: '#92400e' }}>$0 NB premium: {summary.zeroGrossPremiumRows}</span>}
            {(summary.missingLondonLobSetupRows ?? 0) > 0 && <span style={{ color: '#92400e' }}>Missing London LOB setup: {summary.missingLondonLobSetupRows}</span>}
            {(summary.missingSurplusLinesSetupRows ?? 0) > 0 && <span style={{ color: '#92400e' }}>Missing SL setup: {summary.missingSurplusLinesSetupRows}</span>}
          </div>
          {errorItems.length > 0 && (
            <div style={{ display: 'grid', gap: 5, marginTop: 8 }}>
              {errorItems.slice(0, 5).map((item, i) => (
                <div key={i} style={{ borderTop: '1px solid #fca5a5', paddingTop: 5, fontSize: 12, color: '#7f1d1d' }}>
                  <strong>{item.policyNumber ?? '—'}</strong>{item.transactionNumber ? ` / ${item.transactionNumber}` : ''} — {item.message ?? item.code}
                </div>
              ))}
              {errorItems.length > 5 && <div style={{ fontSize: 12, color: '#991b1b' }}>{errorItems.length - 5} more blocking errors…</div>}
            </div>
          )}
          {warningItems.length > 0 && (
            <div style={{ display: 'grid', gap: 5, marginTop: 8 }}>
              {warningItems.slice(0, 5).map((item, i) => (
                <div key={i} style={{ borderTop: '1px solid #fde68a', paddingTop: 5, fontSize: 12, color: '#78350f' }}>
                  <strong>{item.policyNumber ?? '—'}</strong>{item.transactionNumber ? ` / ${item.transactionNumber}` : ''} — {item.message ?? item.code}
                  <span style={{ color: '#92400e', marginLeft: 6 }}>{[item.lineOfBusiness, item.insuredState, formatDate(item.reportingDate)].filter(Boolean).join(' / ')}</span>
                </div>
              ))}
              {warningItems.length > 5 && <div style={{ fontSize: 12, color: '#92400e' }}>{warningItems.length - 5} more warnings in the audit JSON.</div>}
            </div>
          )}
        </>
      )}
    </div>
  )
}

function StatusPill({ status }: { status: string }) {
  const matched = status === 'Matched'
  const mismatch = status === 'Mismatch'
  const bg = matched ? 'var(--green-soft, #f0fdf4)' : mismatch ? 'var(--red-soft, #fef2f2)' : 'var(--surface-2)'
  const color = matched ? 'var(--good-fg)' : mismatch ? 'var(--danger)' : 'var(--ink-3)'
  return (
    <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5, borderRadius: 6, padding: '3px 7px', background: bg, color, fontSize: 11, fontWeight: 700 }}>
      {matched ? <CheckCircle2 size={12} /> : mismatch ? <AlertTriangle size={12} /> : null}
      {status}
    </span>
  )
}

function SubmittedPill() {
  return (
    <span style={{ display: 'inline-flex', alignItems: 'center', gap: 5, borderRadius: 6, padding: '3px 7px', background: 'var(--accent-soft)', color: 'var(--accent)', fontSize: 11, fontWeight: 700 }}>
      <Lock size={12} />
      Submitted
    </span>
  )
}

function Metric({ label, value }: { label: string; value: string }) {
  return (
    <div style={{ border: '1px solid var(--line)', borderRadius: 8, background: 'var(--surface)', padding: '12px 14px', minWidth: 150 }}>
      <div style={{ fontSize: 11, fontWeight: 700, color: 'var(--ink-3)', textTransform: 'uppercase' }}>{label}</div>
      <div style={{ marginTop: 5, fontSize: 18, fontWeight: 700, color: 'var(--ink)' }}>{value}</div>
    </div>
  )
}

function PreviewTable({ preview }: { preview?: BordereauxPremiumPreview }) {
  const rows = preview?.rows ?? []
  return (
    <div style={{ overflowX: 'auto', border: '1px solid var(--line)', borderRadius: 8, background: 'var(--surface)' }}>
      <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 12.5 }}>
        <thead>
          <tr style={{ background: 'var(--surface-2)', borderBottom: '1px solid var(--line)' }}>
            {['Reporting Date', 'Policy', 'Transaction', 'Insured', 'State', 'Gross Premium', 'Commission', 'Fees', 'Net Due'].map((h) => (
              <th key={h} style={{ ...th, textAlign: ['Gross Premium', 'Commission', 'Fees', 'Net Due'].includes(h) ? 'right' : 'left' }}>{h}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={`${row.policyTransactionId}-${row.invoiceId}`} style={{ borderBottom: '1px solid var(--line-2)' }}>
              <td style={td}>{formatDate(row.reportingDate)}</td>
              <td style={{ ...td, fontWeight: 600 }}>{row.policyNumber}</td>
              <td style={td}>{row.transactionType}</td>
              <td style={td}>{row.insuredName}</td>
              <td style={td}>{row.insuredState}</td>
              <td style={{ ...td, textAlign: 'right' }}>{formatCurrency(row.grossPremium)}</td>
              <td style={{ ...td, textAlign: 'right' }}>{formatCurrency(row.grossCommission)}</td>
              <td style={{ ...td, textAlign: 'right' }}>{formatCurrency(row.fees)}</td>
              <td style={{ ...td, textAlign: 'right', fontWeight: 700 }}>{formatCurrency(row.netDueCarrier)}</td>
            </tr>
          ))}
          {rows.length === 0 && (
            <tr>
              <td colSpan={9} style={{ ...td, textAlign: 'center', color: 'var(--ink-4)', padding: 22 }}>No rows for this selection</td>
            </tr>
          )}
        </tbody>
      </table>
    </div>
  )
}

function ReconciliationPanel({ run, onReconciled }: { run?: BordereauxRun; onReconciled: (run: BordereauxRun) => void }) {
  const rows = useMemo(() => safeRows(run), [run])
  const totals = useMemo(() => summarizeRows(rows), [rows])
  const [form, setForm] = useState({
    rowCount: 0,
    grossPremium: 0,
    grossCommission: 0,
    fees: 0,
    netDueCarrier: 0,
  })

  useEffect(() => {
    setForm({
      rowCount: totals.rowCount,
      grossPremium: totals.grossPremium,
      grossCommission: totals.grossCommission,
      fees: totals.fees,
      netDueCarrier: totals.netDueCarrier,
    })
  }, [totals])

  const mutation = useMutation({
    mutationFn: (request: ReconcileBordereauxRunRequest) => reconcileBordereauxRun(run!.id, request),
    onSuccess: (updated) => {
      toast.success(updated.reconciliationStatus === 'Matched' ? 'BDX and Account Current match' : 'Reconciliation mismatch recorded')
      onReconciled(updated)
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not reconcile this run')),
  })

  if (!run) return null

  return (
    <section style={section}>
      <div style={sectionTitle}>Account Current Check</div>
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(150px, 1fr))', gap: 10 }}>
        <NumberField label="Rows" value={form.rowCount} onChange={(value) => setForm((f) => ({ ...f, rowCount: value }))} />
        <NumberField label="Gross Premium" value={form.grossPremium} onChange={(value) => setForm((f) => ({ ...f, grossPremium: value }))} />
        <NumberField label="Commission" value={form.grossCommission} onChange={(value) => setForm((f) => ({ ...f, grossCommission: value }))} />
        <NumberField label="Fees" value={form.fees} onChange={(value) => setForm((f) => ({ ...f, fees: value }))} />
        <NumberField label="Net Due" value={form.netDueCarrier} onChange={(value) => setForm((f) => ({ ...f, netDueCarrier: value }))} />
      </div>
      <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: 12 }}>
        <button
          className="sd-btn primary"
          disabled={mutation.isPending}
          onClick={() => mutation.mutate({
            accountCurrentRowCount: form.rowCount,
            accountCurrentGrossPremiumTotal: form.grossPremium,
            accountCurrentGrossCommissionTotal: form.grossCommission,
            accountCurrentFeesTotal: form.fees,
            accountCurrentNetDueCarrierTotal: form.netDueCarrier,
          })}
        >
          <CheckCircle2 size={14} />
          Reconcile
        </button>
      </div>
    </section>
  )
}

function NumberField({ label, value, onChange }: { label: string; value: number; onChange: (value: number) => void }) {
  return (
    <label style={{ display: 'grid', gap: 5 }}>
      <span style={labelStyle}>{label}</span>
      <input
        type="number"
        step="0.01"
        value={value}
        onChange={(event) => onChange(Number(event.target.value))}
        style={inputStyle}
      />
    </label>
  )
}

function openDownload(url: string, fileName?: string | null) {
  const link = document.createElement('a')
  link.href = url
  if (fileName) link.download = fileName
  link.rel = 'noopener'
  document.body.appendChild(link)
  link.click()
  link.remove()
}

export function BordereauxWorkbenchPage() {
  const queryClient = useQueryClient()
  const [profileId, setProfileId] = useState('')
  const [month, setMonth] = useState(currentMonthValue)
  const [selectedRunId, setSelectedRunId] = useState<string | null>(null)
  const period = useMemo(() => monthBounds(month), [month])

  const profilesQuery = useQuery({
    queryKey: ['bordereaux', 'profiles'],
    queryFn: () => getBordereauxProfiles(),
  })
  const premiumProfiles = useMemo(
    () => (profilesQuery.data ?? []).filter((profile) => profile.reportType === 'Premium'),
    [profilesQuery.data],
  )

  useEffect(() => {
    if (!profileId && premiumProfiles.length > 0) setProfileId(premiumProfiles[0].id)
  }, [premiumProfiles, profileId])

  const previewQuery = useQuery({
    queryKey: ['bordereaux', 'preview', profileId, period.periodStart, period.periodEnd],
    queryFn: () => getBordereauxPremiumPreview(profileId, period.periodStart, period.periodEnd),
    enabled: Boolean(profileId),
  })

  const runsQuery = useQuery({
    queryKey: ['bordereaux', 'runs', profileId],
    queryFn: () => getBordereauxRuns(profileId),
    enabled: Boolean(profileId),
  })

  const selectedRunQuery = useQuery({
    queryKey: ['bordereaux', 'run', selectedRunId],
    queryFn: () => getBordereauxRun(selectedRunId!),
    enabled: Boolean(selectedRunId),
    // Feeds the editable Account Current reconcile figures; a focus refetch would overwrite hand-keyed numbers.
    refetchOnWindowFocus: false,
  })

  const createRun = useMutation({
    mutationFn: () => createBordereauxPremiumRun(profileId, period.periodStart, period.periodEnd),
    onSuccess: (run) => {
      toast.success(`Run ${run.runNumber} created`)
      setSelectedRunId(run.id)
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'runs', profileId] })
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'run', run.id] })
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not create the monthly run')),
  })

  const generatePackage = useMutation({
    mutationFn: (runId: string) => generateBordereauxExportPackage(runId),
    onSuccess: (run) => {
      toast.success('Export package generated')
      queryClient.setQueryData(['bordereaux', 'run', run.id], run)
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'runs', profileId] })
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not generate the export package')),
  })

  const markSubmitted = useMutation({
    mutationFn: ({ runId, reference }: { runId: string; reference: string | null }) =>
      markBordereauxRunSubmitted(runId, reference),
    onSuccess: (run) => {
      toast.success(`Run ${run.runNumber} marked submitted. Its rows won't appear on any later run.`)
      queryClient.setQueryData(['bordereaux', 'run', run.id], run)
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'runs', profileId] })
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'preview'] })
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not mark this run submitted')),
  })

  const confirmMarkSubmitted = (run: BordereauxRun) => {
    const reference = window.prompt(
      `Mark run ${run.runNumber} (${formatDate(run.periodStart)} - ${formatDate(run.periodEnd)}) as sent to the carrier?\n\n`
        + `This locks the run. Its ${run.bordereauxRowCount} row(s) will never appear on another bordereau.\n\n`
        + 'Optional: note how or when it was sent.',
      '',
    )
    if (reference === null) return
    markSubmitted.mutate({ runId: run.id, reference: reference.trim() || null })
  }

  const undoSubmission = useMutation({
    mutationFn: ({ runId, reason }: { runId: string; reason: string }) => undoBordereauxRunSubmission(runId, reason),
    onSuccess: (run) => {
      toast.success(`Run ${run.runNumber} is no longer marked submitted. Its rows will show as unreported again.`)
      queryClient.setQueryData(['bordereaux', 'run', run.id], run)
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'runs', profileId] })
      queryClient.invalidateQueries({ queryKey: ['bordereaux', 'preview'] })
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not undo the submission')),
  })

  const confirmUndoSubmission = (run: BordereauxRun) => {
    const reason = window.prompt(
      `Undo the submission of run ${run.runNumber}?\n\n`
        + 'Only do this if the run was not actually sent to the carrier. Its rows become unreported again and will go on the next run.\n\n'
        + 'Reason (required):',
      '',
    )
    if (reason === null) return
    if (!reason.trim()) {
      toast.error('A reason is required to undo a submission')
      return
    }
    undoSubmission.mutate({ runId: run.id, reason: reason.trim() })
  }

  const downloadFile = useMutation({
    mutationFn: async ({ run, kind }: { run: BordereauxRun; kind: 'london' | 'accountCurrent' }) => {
      const url = kind === 'london'
        ? await getLondonBordereauxDownloadUrl(run.id)
        : await getAccountCurrentDownloadUrl(run.id)
      return {
        url,
        fileName: kind === 'london' ? run.londonBordereauxFileName : run.accountCurrentFileName,
      }
    },
    onSuccess: ({ url, fileName }) => openDownload(url, fileName),
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not get the download link')),
  })

  const selectedProfile = premiumProfiles.find((profile) => profile.id === profileId)
  const selectedRun = selectedRunQuery.data
  const rows = previewQuery.data?.rows ?? []

  return (
    <div style={{ padding: '22px 28px', maxWidth: 1320 }}>
      <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 16, marginBottom: 18 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 20, fontWeight: 750, color: 'var(--ink)' }}>Bordereaux Workbench</h1>
          <div style={{ marginTop: 4, fontSize: 12.5, color: 'var(--ink-3)' }}>London BDX and Account Current runs</div>
        </div>
        <button className="sd-btn outline" onClick={() => { previewQuery.refetch(); runsQuery.refetch() }}>
          <RefreshCcw size={14} />
          Refresh
        </button>
      </div>

      <section style={section}>
        <div style={{ display: 'grid', gridTemplateColumns: 'minmax(260px, 1fr) 170px auto', gap: 12, alignItems: 'end' }}>
          <label style={{ display: 'grid', gap: 5 }}>
            <span style={labelStyle}>Profile</span>
            <select value={profileId} onChange={(event) => { setProfileId(event.target.value); setSelectedRunId(null) }} style={inputStyle}>
              {premiumProfiles.map((profile) => (
                <option key={profile.id} value={profile.id}>{profileLabel(profile)}</option>
              ))}
            </select>
          </label>
          <label style={{ display: 'grid', gap: 5 }}>
            <span style={labelStyle}>Month</span>
            <input type="month" value={month} onChange={(event) => setMonth(event.target.value)} style={inputStyle} />
          </label>
          <button
            className="sd-btn primary"
            disabled={!profileId || createRun.isPending || previewQuery.isLoading}
            onClick={() => createRun.mutate()}
          >
            <Save size={14} />
            Create Run
          </button>
        </div>
        {selectedProfile && (
          <div style={{ marginTop: 10, display: 'flex', gap: 8, flexWrap: 'wrap', color: 'var(--ink-3)', fontSize: 12 }}>
            <span>{selectedProfile.programName}</span>
            <span>{selectedProfile.carrierName}</span>
            {selectedProfile.lineOfBusiness && <span>{selectedProfile.lineOfBusiness}</span>}
            {selectedProfile.stateCode && <span>{selectedProfile.stateCode}</span>}
          </div>
        )}
      </section>

      <section style={section}>
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 12, marginBottom: 12 }}>
          <div style={sectionTitle}>Monthly Preview</div>
          {previewQuery.isFetching && <span style={{ color: 'var(--ink-4)', fontSize: 12 }}>Refreshing</span>}
        </div>
        <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginBottom: 12 }}>
          <Metric label="Rows" value={String(rows.length)} />
          <Metric label="Gross Premium" value={formatCurrency(previewQuery.data?.grossPremiumTotal ?? 0)} />
          <Metric label="Commission" value={formatCurrency(previewQuery.data?.grossCommissionTotal ?? 0)} />
          <Metric label="Net Due" value={formatCurrency(previewQuery.data?.netDueCarrierTotal ?? 0)} />
        </div>
        <PreviewTable preview={previewQuery.data} />
      </section>

      <div style={{ display: 'grid', gridTemplateColumns: 'minmax(280px, 370px) minmax(0, 1fr)', gap: 14, alignItems: 'start' }}>
        <section style={section}>
          <div style={sectionTitle}>Run History</div>
          <div style={{ display: 'grid', gap: 7, marginTop: 10 }}>
            {(runsQuery.data ?? []).map((run) => (
              <button
                key={run.id}
                onClick={() => setSelectedRunId(run.id)}
                style={{
                  border: '1px solid var(--line)',
                  borderRadius: 8,
                  padding: '10px 11px',
                  textAlign: 'left',
                  background: selectedRunId === run.id ? 'var(--accent-soft)' : 'var(--surface)',
                  color: 'var(--ink)',
                  cursor: 'pointer',
                }}
              >
                <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                  <strong style={{ fontSize: 13 }}>Run {run.runNumber}</strong>
                  <span style={{ display: 'inline-flex', gap: 5 }}>
                    {run.status === 'Submitted' && <SubmittedPill />}
                    <StatusPill status={run.reconciliationStatus} />
                  </span>
                </div>
                <div style={{ marginTop: 5, color: 'var(--ink-3)', fontSize: 12 }}>
                  {formatDate(run.periodStart)} - {formatDate(run.periodEnd)}
                </div>
              </button>
            ))}
            {(runsQuery.data ?? []).length === 0 && (
              <div style={{ color: 'var(--ink-4)', fontSize: 12.5, padding: '18px 4px' }}>No runs for this profile</div>
            )}
          </div>
        </section>

        <section style={section}>
          <div style={{ display: 'flex', justifyContent: 'space-between', gap: 12, alignItems: 'center', marginBottom: 12 }}>
            <div style={sectionTitle}>Audit Detail</div>
            {selectedRun && (
              <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap', justifyContent: 'flex-end' }}>
                <StatusPill status={selectedRun.reconciliationStatus} />
                {(() => {
                  const s = parseValidationSummary(selectedRun)
                  const hasErrors = (s?.errors ?? 0) > 0
                  const isSubmitted = selectedRun.status === 'Submitted'
                  const canSubmit = selectedRun.status === 'Generated' && !hasErrors
                  return (
                    <>
                      {isSubmitted && <SubmittedPill />}
                      {isSubmitted && (
                        <button
                          className="sd-btn outline"
                          disabled={undoSubmission.isPending}
                          title="Use only if this run was not actually sent to the carrier"
                          onClick={() => confirmUndoSubmission(selectedRun)}
                        >
                          <Undo2 size={14} />
                          Undo Submission
                        </button>
                      )}
                      {!isSubmitted && (
                        <button
                          className="sd-btn outline"
                          disabled={generatePackage.isPending || hasErrors}
                          title={hasErrors ? 'Resolve blocking validation errors before generating files' : undefined}
                          onClick={() => generatePackage.mutate(selectedRun.id)}
                        >
                          <FileSpreadsheet size={14} />
                          Generate Files
                        </button>
                      )}
                      {!isSubmitted && (
                        <button
                          className="sd-btn primary"
                          disabled={!canSubmit || markSubmitted.isPending}
                          title={
                            hasErrors
                              ? 'Resolve blocking validation errors first'
                              : selectedRun.status !== 'Generated'
                                ? 'Generate the files first'
                                : 'Record that this run was sent to the carrier'
                          }
                          onClick={() => confirmMarkSubmitted(selectedRun)}
                        >
                          <Send size={14} />
                          Mark Submitted
                        </button>
                      )}
                      <button
                        className="sd-btn outline"
                        onClick={() =>
                          downloadBordereauxRunCsv(selectedRun.id).catch((err) =>
                            toast.error(getApiErrorMessage(err, 'Could not download CSV')))
                        }
                      >
                        <Download size={14} />
                        CSV
                      </button>
                    </>
                  )
                })()}
              </div>
            )}
          </div>
          {!selectedRun && (
            <div style={{ display: 'grid', placeItems: 'center', gap: 8, minHeight: 180, color: 'var(--ink-4)', fontSize: 13 }}>
              <Search size={22} />
              Select a run
            </div>
          )}
          {selectedRun && (
            <>
              <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', marginBottom: 12 }}>
                <Metric label="Run Rows" value={String(selectedRun.bordereauxRowCount)} />
                <Metric label="AC Rows" value={String(selectedRun.accountCurrentRowCount)} />
                <Metric label="Status" value={selectedRun.status} />
              </div>
              {selectedRun.status !== 'Submitted' && selectedRun.unsubmittedAt && (
                <div style={{ marginBottom: 12, color: 'var(--ink-3)', fontSize: 12 }}>
                  Submission undone on {new Date(selectedRun.unsubmittedAt).toLocaleString('en-US')}
                  {selectedRun.unsubmitReason ? `: ${selectedRun.unsubmitReason}` : ''}.
                </div>
              )}
              {selectedRun.status === 'Submitted' && (
                <div style={{ marginBottom: 12, color: 'var(--ink-3)', fontSize: 12 }}>
                  Sent to carrier{selectedRun.submittedAt ? ` on ${new Date(selectedRun.submittedAt).toLocaleString('en-US')}` : ''}
                  {selectedRun.submissionReference ? ` (${selectedRun.submissionReference})` : ''}. Files are locked; create a new run for corrections.
                </div>
              )}
              {(selectedRun.londonBordereauxFileName || selectedRun.accountCurrentFileName) && (
                <div style={{ display: 'grid', gap: 7, marginBottom: 12, color: 'var(--ink-3)', fontSize: 12 }}>
                  {selectedRun.londonBordereauxFileName && (
                    <FileDownloadRow
                      label={selectedRun.londonBordereauxFileName}
                      disabled={downloadFile.isPending}
                      onClick={() => downloadFile.mutate({ run: selectedRun, kind: 'london' })}
                    />
                  )}
                  {selectedRun.accountCurrentFileName && (
                    <FileDownloadRow
                      label={selectedRun.accountCurrentFileName}
                      disabled={downloadFile.isPending}
                      onClick={() => downloadFile.mutate({ run: selectedRun, kind: 'accountCurrent' })}
                    />
                  )}
                </div>
              )}
              <ValidationPanel run={selectedRun} />
              <div style={{ display: 'grid', gap: 10 }}>
                <SnapshotBlock title="Validation Summary" json={selectedRun.validationSummaryJson} />
                <SnapshotBlock title="Profile Snapshot" json={selectedRun.profileSnapshotJson} />
                <SnapshotBlock title="Reconciliation" json={selectedRun.reconciliationSummaryJson} />
                <SnapshotBlock title="Source Rows" json={selectedRun.sourceRowsSnapshotJson} compact />
              </div>
            </>
          )}
        </section>
      </div>

      <ReconciliationPanel
        run={selectedRun}
        onReconciled={(run) => {
          queryClient.setQueryData(['bordereaux', 'run', run.id], run)
          queryClient.invalidateQueries({ queryKey: ['bordereaux', 'runs', profileId] })
        }}
      />
    </div>
  )
}

function FileDownloadRow({ label, disabled, onClick }: { label: string; disabled: boolean; onClick: () => void }) {
  return (
    <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 10, border: '1px solid var(--line-2)', borderRadius: 8, padding: '7px 9px', background: 'var(--surface-2)' }}>
      <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{label}</span>
      <button type="button" className="sd-btn outline sm" disabled={disabled} onClick={onClick}>
        <Download size={13} />
        Download
      </button>
    </div>
  )
}

function SnapshotBlock({ title, json, compact = false }: { title: string; json: string; compact?: boolean }) {
  return (
    <div style={{ border: '1px solid var(--line)', borderRadius: 8, overflow: 'hidden', background: 'var(--surface)' }}>
      <div style={{ padding: '8px 10px', borderBottom: '1px solid var(--line-2)', background: 'var(--surface-2)', display: 'flex', alignItems: 'center', gap: 7, fontSize: 12, fontWeight: 700, color: 'var(--ink-2)' }}>
        <FileSpreadsheet size={14} />
        {title}
      </div>
      <pre style={{ margin: 0, maxHeight: compact ? 180 : 130, overflow: 'auto', padding: 10, fontSize: 11.5, lineHeight: 1.45, color: 'var(--ink-3)', whiteSpace: 'pre-wrap' }}>
        {formatJson(json)}
      </pre>
    </div>
  )
}

function formatJson(json: string) {
  try {
    return JSON.stringify(JSON.parse(json), null, 2)
  } catch {
    return json
  }
}

const section: React.CSSProperties = {
  border: '1px solid var(--line)',
  borderRadius: 8,
  background: 'var(--surface)',
  padding: 14,
  marginBottom: 14,
}

const sectionTitle: React.CSSProperties = {
  color: 'var(--ink)',
  fontSize: 13,
  fontWeight: 750,
}

const labelStyle: React.CSSProperties = {
  color: 'var(--ink-3)',
  fontSize: 11,
  fontWeight: 700,
  textTransform: 'uppercase',
}

const inputStyle: React.CSSProperties = {
  height: 34,
  border: '1px solid var(--line)',
  borderRadius: 6,
  background: 'var(--surface)',
  color: 'var(--ink)',
  padding: '0 10px',
  fontSize: 12.5,
}

const th: React.CSSProperties = {
  padding: '9px 10px',
  color: 'var(--ink-3)',
  fontSize: 11,
  fontWeight: 700,
  textTransform: 'uppercase',
  whiteSpace: 'nowrap',
}

const td: React.CSSProperties = {
  padding: '8px 10px',
  color: 'var(--ink)',
  whiteSpace: 'nowrap',
}
