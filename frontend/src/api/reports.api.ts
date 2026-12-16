import { apiClient } from './client'
import type {
  TrustReconciliation,
  PayableAging,
  BrokerArAging,
  CommissionSummary,
  InvoiceTotalsByPolicyTransaction,
  InvoiceTotalsByProgram,
  PostBindFollowUp,
  ManagerQueue,
  UnassignedProgramCleanup,
  AuthorityApprovalActivity,
  DeclineReasonReport,
  ClearanceOverrideReport,
  RenewalsUpcoming,
  BoundByPeriod,
  HitRatioByCarrier,
  WrittenPremium,
  SubmissionPipeline,
  UwWorkload,
  LicenseExpirationRow,
  OpenSubjectivityRow,
} from '@/types/report.types'

const BASE = '/reports'

export const getTrustReconciliation = (asOf?: string): Promise<TrustReconciliation> =>
  apiClient.get(`${BASE}/accounting/trust-reconciliation`, { params: asOf ? { asOf } : {} }).then(r => r.data)

export const getCarrierPayableAging = (): Promise<PayableAging> =>
  apiClient.get(`${BASE}/accounting/carrier-payable-aging`).then(r => r.data)

export const getSlTaxAging = (): Promise<PayableAging> =>
  apiClient.get(`${BASE}/accounting/sl-tax-aging`).then(r => r.data)

export const getBrokerArAging = (): Promise<BrokerArAging> =>
  apiClient.get(`${BASE}/accounting/broker-ar-aging`).then(r => r.data)

export const getCommissionSummary = (months = 12): Promise<CommissionSummary> =>
  apiClient.get(`${BASE}/accounting/commission-summary`, { params: { months } }).then(r => r.data)

export const getInvoiceTotalsByPolicyTransaction = (): Promise<InvoiceTotalsByPolicyTransaction> =>
  apiClient.get(`${BASE}/accounting/invoice-totals-by-policy-transaction`).then(r => r.data)

export const getInvoiceTotalsByProgram = (programId?: string | null): Promise<InvoiceTotalsByProgram> =>
  apiClient.get(`${BASE}/accounting/invoice-totals-by-program`, { params: programId ? { programId } : {} }).then(r => r.data)

export const getPostBindFollowUp = (): Promise<PostBindFollowUp> =>
  apiClient.get(`${BASE}/operations/post-bind-follow-up`).then(r => r.data)

export const getManagerQueue = (): Promise<ManagerQueue> =>
  apiClient.get(`${BASE}/operations/manager-queue`).then(r => r.data)

export const getUnassignedProgramCleanup = (): Promise<UnassignedProgramCleanup> =>
  apiClient.get(`${BASE}/operations/unassigned-program-cleanup`).then(r => r.data)

export const getAuthorityApprovalActivity = (): Promise<AuthorityApprovalActivity> =>
  apiClient.get(`${BASE}/operations/authority-approvals`).then(r => r.data)

export const getDeclineReasonReport = (): Promise<DeclineReasonReport> =>
  apiClient.get(`${BASE}/operations/decline-reasons`).then(r => r.data)

export const getClearanceOverrideReport = (): Promise<ClearanceOverrideReport> =>
  apiClient.get(`${BASE}/operations/clearance-overrides`).then(r => r.data)

export const getRenewalsUpcoming = (daysAhead = 90): Promise<RenewalsUpcoming> =>
  apiClient.get(`${BASE}/production/renewals-upcoming`, { params: { daysAhead } }).then(r => r.data)

export const getBoundByPeriod = (dateFrom?: string, dateTo?: string): Promise<BoundByPeriod> =>
  apiClient.get(`${BASE}/production/bound-by-period`, { params: { dateFrom, dateTo } }).then(r => r.data)

export const getHitRatioByCarrier = (dateFrom?: string, dateTo?: string): Promise<HitRatioByCarrier> =>
  apiClient.get(`${BASE}/production/hit-ratio-by-carrier`, { params: { dateFrom, dateTo } }).then(r => r.data)

export const getWrittenPremium = (dateFrom?: string, dateTo?: string): Promise<WrittenPremium> =>
  apiClient.get(`${BASE}/production/written-premium`, { params: { dateFrom, dateTo } }).then(r => r.data)

export const getSubmissionPipeline = (dateFrom?: string, dateTo?: string): Promise<SubmissionPipeline> =>
  apiClient.get(`${BASE}/production/submission-pipeline`, { params: { dateFrom, dateTo } }).then(r => r.data)

export const getUwWorkload = (): Promise<UwWorkload> =>
  apiClient.get(`${BASE}/production/uw-workload`).then(r => r.data)

export const getLicenseExpirations = (withinDays: number): Promise<LicenseExpirationRow[]> =>
  apiClient.get(`${BASE}/compliance/license-expirations`, { params: { withinDays } }).then(r => r.data)

export const getOpenSubjectivities = (): Promise<OpenSubjectivityRow[]> =>
  apiClient.get(`${BASE}/compliance/open-subjectivities`).then(r => r.data)
