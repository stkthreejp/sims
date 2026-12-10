import { apiClient } from './client'
import type { TaskInstanceListItem, TaskInstance, TaskAuditEntry, TaskInstanceStatus, UserDelegation } from '@/types/task.types'

export const tasksApi = {
  getMyQueue: () =>
    apiClient.get<TaskInstanceListItem[]>('/tasks/my-queue').then((r) => r.data),

  getUnassigned: () =>
    apiClient.get<TaskInstanceListItem[]>('/tasks/unassigned').then((r) => r.data),

  getDelegations: (all = false) =>
    apiClient.get<UserDelegation[]>('/tasks/delegations', { params: { all } }).then((r) => r.data),

  createDelegation: (data: { userId?: string; delegateToUserId: string; startDate: string; endDate: string }) =>
    apiClient.post<UserDelegation>('/tasks/delegations', data).then((r) => r.data),

  endDelegation: (id: string) =>
    apiClient.delete(`/tasks/delegations/${id}`),

  getByEntity: (entityType: string, entityId: string) =>
    apiClient.get<TaskInstanceListItem[]>(`/tasks/${entityType}/${entityId}`).then((r) => r.data),

  getById: (id: string) =>
    apiClient.get<TaskInstance>(`/tasks/${id}`).then((r) => r.data),

  updateStatus: (id: string, newStatus: TaskInstanceStatus, notes?: string) =>
    apiClient.patch<TaskInstance>(`/tasks/${id}/status`, { newStatus, notes }).then((r) => r.data),

  reassign: (id: string, newUserId: string) =>
    apiClient.patch<TaskInstance>(`/tasks/${id}/reassign`, { newUserId }).then((r) => r.data),

  getAudit: (id: string) =>
    apiClient.get<TaskAuditEntry[]>(`/tasks/${id}/audit`).then((r) => r.data),
}
