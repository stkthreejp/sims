import { apiClient } from './client'
import type {
  ClaimsHandler,
  ClaimsHandlerAssignment,
  ClaimsHandlerAssignmentUpsert,
  ClaimsHandlerUpsert,
} from '@/types/claimsHandler.types'

export const claimsHandlersApi = {
  getAll: (includeInactive = true) =>
    apiClient.get<ClaimsHandler[]>('/claims-handlers', { params: { includeInactive } }).then((r) => r.data),

  create: (data: ClaimsHandlerUpsert) =>
    apiClient.post<ClaimsHandler>('/claims-handlers', data).then((r) => r.data),

  update: (id: string, data: ClaimsHandlerUpsert) =>
    apiClient.put<ClaimsHandler>(`/claims-handlers/${id}`, data).then((r) => r.data),

  delete: (id: string) => apiClient.delete(`/claims-handlers/${id}`),

  getAssignments: () =>
    apiClient.get<ClaimsHandlerAssignment[]>('/claims-handlers/assignments').then((r) => r.data),

  createAssignment: (data: ClaimsHandlerAssignmentUpsert) =>
    apiClient.post<ClaimsHandlerAssignment>('/claims-handlers/assignments', data).then((r) => r.data),

  updateAssignment: (id: string, data: ClaimsHandlerAssignmentUpsert) =>
    apiClient.put<ClaimsHandlerAssignment>(`/claims-handlers/assignments/${id}`, data).then((r) => r.data),

  deleteAssignment: (id: string) => apiClient.delete(`/claims-handlers/assignments/${id}`),
}
