import { apiClient } from './client'
import type { Attachment, DocumentType } from '@/types/attachment.types'

export type DocumentTemplate = {
  id: string
  name: string
  entityType: string
  kind: 'Document' | 'Email' | 'DocumentAndEmail'
}

export type GenerateDocumentRequest = {
  templateId: string
  entityType: string
  entityId: string
  documentType?: DocumentType
}

export type GenerateDocumentResponse = {
  url: string
  attachment: Attachment
}

export type ProposalSendDraftResponse = {
  generatedDocument: GenerateDocumentResponse
  communicationId: string
}

export const documentGenerationApi = {
  getTemplates: (entityType: string) =>
    apiClient
      .get<DocumentTemplate[]>('/document-templates', { params: { entityType } })
      .then((r) => r.data.filter((t) => t.kind !== 'Email')),

  generate: (data: GenerateDocumentRequest) =>
    apiClient.post<GenerateDocumentResponse>('/document-generation', data).then((r) => r.data),

  // Proposals use the Doc Library template set up for the quote's program / carrier / line / state.
  getProposalHtml: (quoteId: string) =>
    apiClient
      .get<string>(`/quotes/${quoteId}/proposal/html`, { responseType: 'text' as any })
      .then((r) => r.data),

  saveProposalHtml: (quoteId: string) =>
    apiClient
      .post<GenerateDocumentResponse>(`/quotes/${quoteId}/proposal/html`)
      .then((r) => r.data),

  saveProposalPdf: (quoteId: string) =>
    apiClient
      .post<GenerateDocumentResponse>(`/quotes/${quoteId}/proposal/pdf`)
      .then((r) => r.data),

  createProposalSendDraft: (quoteId: string) =>
    apiClient
      .post<ProposalSendDraftResponse>(`/quotes/${quoteId}/proposal/send-draft`)
      .then((r) => r.data),
}
