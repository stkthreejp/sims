import { apiClient } from './client'
import type { NoticeRequirementPreview, NoticeRequirementRule, NoticeRuleType, UpsertNoticeRequirementRule } from '@/types/policy.types'

export const noticeRulesApi = {
  getAll: (includeInactive = false) =>
    apiClient.get<NoticeRequirementRule[]>('/notice-rules', { params: { includeInactive } }).then((r) => r.data),

  preview: (params: { state: string; noticeType: NoticeRuleType; lineOfBusiness: string; reasonCode?: string; asOf?: string }) =>
    apiClient.get<NoticeRequirementPreview>('/notice-rules/preview', { params }).then((r) => r.data),

  create: (data: UpsertNoticeRequirementRule) =>
    apiClient.post<NoticeRequirementRule>('/notice-rules', data).then((r) => r.data),

  update: (id: string, data: UpsertNoticeRequirementRule) =>
    apiClient.put<NoticeRequirementRule>(`/notice-rules/${id}`, data).then((r) => r.data),

  remove: (id: string) => apiClient.delete(`/notice-rules/${id}`).then(() => undefined),
}
