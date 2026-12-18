import { apiClient } from './client'
import type { Quote, QuoteListItem, QuoteStatus, QuoteCreate, QuoteUpdate, QuoteBind, BindRequirements, Subjectivity, UpdateSubjectivityClearance, CommissionOverrideRequest, InvoicePreview, Note, Attachment, RatingResult, RateQuoteRequest, AutoSafetySummary, AutoSafetyRefresh, AutoSafetyDetail, QuoteChecklistItem, QuotePolicyFormSelection, QuotePolicyFormSelectionUpsert } from '@/types/quote.types'
import type { PagedResult, QueryParameters } from '@/types/common.types'

export const quotesApi = {
  getAll: (params: QueryParameters) =>
    apiClient.get<PagedResult<QuoteListItem>>('/quotes', { params }).then((r) => r.data),

  getBySubmission: (submissionId: string) =>
    apiClient.get<QuoteListItem[]>(`/quotes/by-submission/${submissionId}`).then((r) => r.data),

  getById: (id: string) =>
    apiClient.get<Quote>(`/quotes/${id}`).then((r) => r.data),

  create: (data: QuoteCreate) =>
    apiClient.post<Quote>('/quotes', data).then((r) => r.data),

  update: (id: string, data: QuoteUpdate) =>
    apiClient.put<Quote>(`/quotes/${id}`, data).then((r) => r.data),

  setStatus: (id: string, status: QuoteStatus) =>
    apiClient.post<Quote>(`/quotes/${id}/status`, { status }).then((r) => r.data),

  bind: (id: string, data: QuoteBind) =>
    apiClient.post<Quote>(`/quotes/${id}/bind`, data).then((r) => r.data),

  getBindRequirements: (id: string, bindDate?: string) =>
    apiClient.get<BindRequirements>(`/quotes/${id}/bind-requirements`, { params: bindDate ? { bindDate } : undefined }).then((r) => r.data),

  getSubjectivities: (id: string) =>
    apiClient.get<Subjectivity[]>(`/quotes/${id}/subjectivities`).then((r) => r.data),

  updateSubjectivityClearance: (id: string, subjectivityId: string, data: UpdateSubjectivityClearance) =>
    apiClient.patch<Subjectivity>(`/quotes/${id}/subjectivities/${subjectivityId}/clearance`, data).then((r) => r.data),

  getInvoicePreview: (id: string) =>
    apiClient.get<InvoicePreview>(`/quotes/${id}/invoice-preview`).then((r) => r.data),

  commissionOverride: (id: string, data: CommissionOverrideRequest) =>
    apiClient.post<Quote>(`/quotes/${id}/commission-override`, data).then((r) => r.data),

  rate: (id: string, data: RateQuoteRequest) =>
    apiClient.post<RatingResult>(`/quotes/${id}/rate`, data).then((r) => r.data),

  shadowRate: (id: string, data: RateQuoteRequest) =>
    apiClient.post(`/quotes/${id}/shadow-rate`, data).then((r) => r.data),

  // Returns null when no snapshot exists yet (404 from API).
  getRatingSnapshot: (id: string) =>
    apiClient.get<RatingResult>(`/quotes/${id}/rating-snapshot`)
      .then((r) => r.data)
      .catch((err) => {
        if (err?.response?.status === 404) return null
        throw err
      }),

  getAutoSafety: (id: string) =>
    apiClient.get<AutoSafetySummary>(`/quotes/${id}/auto-safety`).then((r) => r.data),

  getAutoSafetyDetails: (id: string, kind: string, basic?: string) =>
    apiClient.get<AutoSafetyDetail[]>(`/quotes/${id}/auto-safety/details`, { params: { kind, basic } }).then((r) => r.data),

  refreshAutoSafety: (id: string) =>
    apiClient.post<AutoSafetyRefresh>(`/quotes/${id}/auto-safety/refresh`).then((r) => r.data),

  generateAutoSafetyReport: (id: string) =>
    apiClient.post<Attachment>(`/quotes/${id}/auto-safety/report`).then((r) => r.data),

  delete: (id: string) =>
    apiClient.delete(`/quotes/${id}`),

  // Notes
  getNotes: (quoteId: string) =>
    apiClient.get<Note[]>(`/quotes/${quoteId}/notes`).then((r) => r.data),

  createNote: (quoteId: string, data: { subject?: string; body: string }) =>
    apiClient.post<Note>(`/quotes/${quoteId}/notes`, data).then((r) => r.data),

  updateNote: (quoteId: string, noteId: string, data: { subject?: string; body: string }) =>
    apiClient.put<Note>(`/quotes/${quoteId}/notes/${noteId}`, data).then((r) => r.data),

  deleteNote: (quoteId: string, noteId: string) =>
    apiClient.delete(`/quotes/${quoteId}/notes/${noteId}`),

  togglePinNote: (quoteId: string, noteId: string) =>
    apiClient.patch<Note>(`/quotes/${quoteId}/notes/${noteId}/pin`).then((r) => r.data),

  // Attachments
  getAttachments: (quoteId: string) =>
    apiClient.get<Attachment[]>(`/quotes/${quoteId}/attachments`).then((r) => r.data),

  uploadAttachment: (quoteId: string, file: File, description?: string) => {
    const formData = new FormData()
    formData.append('file', file)
    if (description) formData.append('description', description)
    return apiClient.post<Attachment>(`/quotes/${quoteId}/attachments`, formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    }).then((r) => r.data)
  },

  downloadAttachment: (quoteId: string, attachmentId: string) =>
    apiClient.get(`/quotes/${quoteId}/attachments/${attachmentId}/download`, { responseType: 'blob' }),

  deleteAttachment: (quoteId: string, attachmentId: string) =>
    apiClient.delete(`/quotes/${quoteId}/attachments/${attachmentId}`),

  // Checklist
  getChecklist: (quoteId: string, stages?: QuoteChecklistItem['stage'][]) => {
    const params = new URLSearchParams()
    stages?.forEach((stage) => params.append('stages', stage))
    return apiClient.get<QuoteChecklistItem[]>(`/quotes/${quoteId}/checklist`, { params }).then((r) => r.data)
  },

  toggleChecklistItem: (quoteId: string, itemId: string, isCompleted: boolean) =>
    apiClient.patch<QuoteChecklistItem>(`/quotes/${quoteId}/checklist/${itemId}/toggle`, { isCompleted }).then((r) => r.data),

  // Policy forms reviewed before proposal / issuance
  getPolicyForms: (quoteId: string) =>
    apiClient.get<QuotePolicyFormSelection[]>(`/quotes/${quoteId}/policy-forms`).then((r) => r.data),

  savePolicyForms: (quoteId: string, forms: QuotePolicyFormSelectionUpsert[]) =>
    apiClient.put<QuotePolicyFormSelection[]>(`/quotes/${quoteId}/policy-forms`, forms).then((r) => r.data),

  resetPolicyForms: (quoteId: string) =>
    apiClient.post<QuotePolicyFormSelection[]>(`/quotes/${quoteId}/policy-forms/reset`).then((r) => r.data),
}
