import { apiClient } from './client'
import type { BinderCapacityLimitUpsert, BinderCapacityQuoteCheck, BinderCapacityUtilization } from '@/types/binderCapacity.types'

export const binderCapacityApi = {
  getLimits: (includeInactive = true) =>
    apiClient.get<BinderCapacityUtilization[]>('/admin/binder-capacity/limits', { params: { includeInactive } }).then((r) => r.data),

  createLimit: (data: BinderCapacityLimitUpsert) =>
    apiClient.post<BinderCapacityUtilization>('/admin/binder-capacity/limits', data).then((r) => r.data),

  updateLimit: (id: string, data: BinderCapacityLimitUpsert) =>
    apiClient.put<BinderCapacityUtilization>(`/admin/binder-capacity/limits/${id}`, data).then((r) => r.data),

  deleteLimit: (id: string) =>
    apiClient.delete(`/admin/binder-capacity/limits/${id}`).then(() => undefined),

  /** Utilization report (reports.view). */
  getUtilization: (includeInactive = false) =>
    apiClient.get<BinderCapacityUtilization[]>('/reports/operations/binder-capacity', { params: { includeInactive } }).then((r) => r.data),

  /** What binding a quote would do to binder capacity. */
  checkQuote: (quoteId: string, effectiveDate?: string) =>
    apiClient.get<BinderCapacityQuoteCheck>(`/quotes/${quoteId}/binder-capacity`, { params: effectiveDate ? { effectiveDate } : {} }).then((r) => r.data),
}
