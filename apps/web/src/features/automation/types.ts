export type FieldType = 'number' | 'text' | 'yesno'
export interface TriggerField { name: string; label: string; type: FieldType }
export interface TriggerDef { key: string; label: string; area: string; example: string; fields: TriggerField[] }
export interface Condition { field: string; op: string; value: string }
export type ActionKind = 'notify' | 'message' | 'task'
export interface RuleAction { kind: ActionKind; roleIds?: string[] | null; userIds?: string[] | null; channel?: 'Sms' | 'Email' | 'WhatsApp' | null; to?: string | null; subject?: string | null; title?: string | null; body?: string | null; dueHours?: number | null; severity?: 'info' | 'warning' | 'critical' | null }
export interface Rule {
  id: string; name: string; branchId?: string | null; trigger: string; triggerLabel: string; matchAll: boolean; conditions: Condition[]; actions: RuleAction[]; active: boolean; cooldownMinutes: number
  createdAt: string; createdByName: string; updatedAt?: string | null; updatedByName?: string | null; runCount: number; lastRunAt?: string | null; lastError?: string | null
}
export interface SaveRule { name: string; branchId: string | null; trigger: string; matchAll: boolean; conditions: Condition[]; actions: RuleAction[]; active: boolean; cooldownMinutes: number }
export interface Catalogue { triggers: TriggerDef[]; roles: { id: string; name: string }[]; users: { id: string; name: string }[]; branches: { id: string; name: string }[] }
export interface RuleRun { id: string; summary: string; outcome: 'Done' | 'Quiet' | 'Failed'; detail?: string | null; at: string }
export interface TestResult { matches: boolean; conditions: string[]; actions: string[]; problem?: string | null }

export interface InboxItem { id: string; title: string; body: string; link?: string | null; severity: 'info' | 'warning' | 'critical'; source?: string | null; createdAt: string; readAt?: string | null }
export interface InboxPage { unread: number; openTasks: number; items: InboxItem[] }
export interface FollowUp { id: string; title: string; details: string; link?: string | null; dueAt: string; overdue: boolean; status: 'Open' | 'Done' | 'Cancelled'; assignedTo: string[]; createdAt: string; doneAt?: string | null; doneByName?: string | null; note?: string | null; ruleName?: string | null }

export type CustomFieldType = 'text' | 'number' | 'date' | 'choice' | 'yesno'
export type FieldEntity = 'guest' | 'employee' | 'product' | 'supplier' | 'room' | 'member'
export interface CustomField { id: string; entity: FieldEntity; key: string; label: string; type: CustomFieldType; options: string[]; sort: number; active: boolean }
export interface FieldValue { fieldId: string; key: string; label: string; type: CustomFieldType; options: string[]; value?: string | null; updatedAt?: string | null; updatedByName?: string | null }
export interface RecordFields { entity: FieldEntity; recordId: string; canEdit: boolean; fields: FieldValue[] }

export const ENTITY_LABELS: Record<FieldEntity, string> = { guest: 'Guests', employee: 'Staff', product: 'Products', supplier: 'Suppliers', room: 'Rooms', member: 'Members' }
export const OPS: Record<FieldType, { value: string; label: string }[]> = {
  number: [{ value: 'gte', label: 'is at least' }, { value: 'gt', label: 'is more than' }, { value: 'lte', label: 'is at most' }, { value: 'lt', label: 'is less than' }, { value: 'eq', label: 'is' }, { value: 'ne', label: 'is not' }],
  text: [{ value: 'eq', label: 'is' }, { value: 'ne', label: 'is not' }, { value: 'contains', label: 'contains' }],
  yesno: [{ value: 'eq', label: 'is' }],
}
