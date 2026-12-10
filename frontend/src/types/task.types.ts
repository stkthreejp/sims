import type { PolicyTransactionStatus, TransactionType } from './policy.types'

export type TaskEntityType = 'Account' | 'Submission' | 'Policy' | 'PolicyTransaction' | 'ComplianceDocument' | 'Quote'
export type TaskInstanceStatus = 'Open' | 'InProgress' | 'Blocked' | 'Closed' | 'Cancelled'
export type TaskPriority = 'Low' | 'Medium' | 'High'
export type TaskAuditAction =
  | 'Created' | 'Assigned' | 'Reassigned' | 'StatusChanged' | 'PriorityChanged'
  | 'DueDateChanged' | 'Completed' | 'Cancelled' | 'Escalated' | 'ReminderSent'
  | 'OverdueNotified' | 'DigestSent' | 'Note'

export interface TaskAuditEntry {
  id: string
  userId?: string
  userName?: string
  action: TaskAuditAction
  oldValue?: string
  newValue?: string
  notes?: string
  timestamp: string
}

export interface TaskInstanceListItem {
  id: string
  taskTypeName: string
  entityType: TaskEntityType
  entityId: string
  assignedUserId?: string
  assignedUserName?: string
  status: TaskInstanceStatus
  priority: TaskPriority
  dueDate: string
  visibleFrom?: string
  isOverdue: boolean
  escalationLevel: number
  policyTransactionNumber?: string
  policyTransactionType?: TransactionType
  policyTransactionStatus?: PolicyTransactionStatus
  createdAt: string
}

export interface TaskInstance extends TaskInstanceListItem {
  taskTypeId: string
  workflowStepId?: string
  assignedRoleExpression?: string
  completedAt?: string
  completedByUserId?: string
  completedByUserName?: string
  referenceUrl?: string
  auditEntries: TaskAuditEntry[]
}

// Admin types

export interface SystemEventField {
  name: string
  kind: 'date' | 'text' | 'id' | 'number'
  description: string
}

export interface SystemEvent {
  id: string
  eventName: string
  description?: string
  /** Record type the event fires on; templates must use the same entity type. */
  entityType?: TaskEntityType
  /** Fields usable in formulas (date fields) and trigger conditions. */
  fields: SystemEventField[]
}

export interface WorkflowStep {
  id: string
  stepOrder: number
  taskTypeId: string
  taskTypeName: string
  dependsOnStepId?: string
  triggerCondition?: string
}

export interface WorkflowTemplateListItem {
  id: string
  name: string
  description?: string
  isActive: boolean
  triggerEventId: string
  triggerEventName: string
  entityType: TaskEntityType
  stepCount: number
  emailActionCount?: number
  createdAt: string
}

export interface WorkflowTemplate extends WorkflowTemplateListItem {
  steps: WorkflowStep[]
  emailActions: WorkflowEmailAction[]
}

export type WorkflowEmailSendMode = 'Draft' | 'Automatic'

export interface WorkflowEmailAction {
  id?: string
  name: string
  stepOrder: number
  isActive: boolean
  triggerCondition?: string | null
  emailTemplateId: string
  emailTemplateName?: string
  purpose: string
  toRecipients: string
  ccRecipients?: string | null
  replyTo?: string | null
  attachmentTemplateIds: string[]
  attachExistingDocumentTypes: string[]
  sendMode: WorkflowEmailSendMode
  sendDateFormula?: string | null
  onlyIfPolicyActive: boolean
}

export type AutomatedEmailStatus =
  | 'Pending'
  | 'Processing'
  | 'DraftCreated'
  | 'Sent'
  | 'Skipped'
  | 'Failed'
  | 'Cancelled'

export interface AutomatedEmail {
  id: string
  workflowEmailActionId: string
  actionName: string
  workflowTemplateName: string
  sendMode: WorkflowEmailSendMode
  eventName: string
  entityType: TaskEntityType
  entityId: string
  policyId: string | null
  policyNumber: string | null
  policyTransactionId: string | null
  dueAt: string
  status: AutomatedEmailStatus
  attempts: number
  processedAt: string | null
  note: string | null
  outboundCommunicationId: string | null
  communicationStatus: string | null
  subject: string | null
  toAddress: string | null
  createdAt: string
}

export interface HolidayCalendar {
  id: string
  date: string
  name: string
}

export interface EscalationRule {
  id: string
  taskTypeId?: string
  taskTypeName?: string
  hoursOverdue: number
  notifyRoleName: string
  increasePriority: boolean
  isActive: boolean
  createdAt: string
}

export interface TaskType {
  id: string
  name: string
  description?: string
  defaultPriority: TaskPriority
  assignedRoleTemplate?: string
  dueDateFormula?: string
  visibleFromFormula?: string
  isActive: boolean
  parentTaskTypeId?: string
  parentTaskTypeName?: string
}

export interface TaskTypeListItem {
  id: string
  name: string
  defaultPriority: TaskPriority
  isActive: boolean
  childCount: number
}

export interface UserDelegation {
  id: string
  userId: string
  userName?: string
  delegateToUserId: string
  delegateToUserName?: string
  startDate: string
  endDate: string
  isCurrent: boolean
}
