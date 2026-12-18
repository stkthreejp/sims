import type { LucideIcon } from 'lucide-react'
import {
  Users, KeyRound, Boxes, Handshake, ShieldCheck, Hash, FileCheck2, BadgeCheck, BookOpenCheck,
  LayoutTemplate, Sliders, FlaskConical, Receipt, FileBarChart2, ListChecks, GitMerge, Calendar,
  AlertOctagon, Database, Settings2, Bot, Scale, FileStack, Calculator, Workflow, Server, HandCoins, Mail, Gauge,
} from 'lucide-react'
import type { usePermissions } from '@/hooks/usePermissions'

type Perms = ReturnType<typeof usePermissions>

export interface AdminNavItem {
  to: string
  label: string
  icon: LucideIcon
  description: string
  visible: (p: Perms) => boolean
}

export interface AdminNavGroup {
  id: string
  label: string
  icon: LucideIcon
  description: string
  items: AdminNavItem[]
}

// Single source for the grouped Admin menu (sidebar) and the /admin home page.
// Visibility rules mirror the route guards in App.tsx — keep them in sync.
export const ADMIN_NAV_GROUPS: AdminNavGroup[] = [
  {
    id: 'people',
    label: 'People & Access',
    icon: Users,
    description: 'Who can sign in and what each role can do.',
    items: [
      { to: '/users', label: 'Users', icon: Users, description: 'Manage system users and roles.', visible: (p) => p.canViewUsers },
      { to: '/admin/role-permissions', label: 'Role Permissions', icon: KeyRound, description: 'Which sections and actions each role can access.', visible: (p) => p.canManageRoles },
    ],
  },
  {
    id: 'programs',
    label: 'Programs & UW',
    icon: Boxes,
    description: 'Programs, carriers, lines, states and underwriting rules.',
    items: [
      { to: '/admin/programs', label: 'Programs', icon: Boxes, description: 'Program > Carrier > LOB > State setup.', visible: (p) => p.canManageUnderwritingControls },
      { to: '/admin/underwriting-controls', label: 'UW Controls', icon: ShieldCheck, description: 'Rules, blockers, referrals and document checklists.', visible: (p) => p.canManageUnderwritingControls },
      { to: '/admin/intermediaries', label: 'Intermediaries', icon: Handshake, description: 'Broker records and brokerage setup.', visible: (p) => p.canManageSystem },
      { to: '/admin/binder-capacity', label: 'Binder Capacity', icon: Gauge, description: 'Written premium against binder limits.', visible: (p) => p.canManageSystem },
      { to: '/admin/policy-numbers', label: 'Policy Numbers', icon: Hash, description: 'Policy number assignment by carrier, line and state.', visible: (p) => p.canManageUnderwriting },
    ],
  },
  {
    id: 'compliance',
    label: 'Licensing & Legal',
    icon: Scale,
    description: 'Surplus lines setup, licenses and legal requirements.',
    items: [
      { to: '/admin/surplus-lines', label: 'Surplus Lines', icon: FileCheck2, description: 'State filing broker, license, wording and fees.', visible: (p) => p.canManageSystem },
      { to: '/admin/company-licenses', label: 'Company Licenses', icon: BadgeCheck, description: 'Surplus lines licenses for SMM and brokers.', visible: (p) => p.canManageSystem },
      { to: '/admin/notice-rules', label: 'Notice Rules', icon: Calendar, description: 'Statutory minimum notice days for cancellations and non-renewals.', visible: (p) => p.canManageSystem },
      { to: '/admin/legal-requirements', label: 'Legal Tracker', icon: BookOpenCheck, description: 'Cancellation and non-renewal requirements.', visible: (p) => p.canManageSystem },
    ],
  },
  {
    id: 'documents',
    label: 'Forms & Documents',
    icon: FileStack,
    description: 'Document templates and policy forms.',
    items: [
      { to: '/document-library', label: 'Doc Library', icon: LayoutTemplate, description: 'Templates for policies, submissions and more.', visible: (p) => p.canViewDocumentLibrary },
      { to: '/admin/policy-forms', label: 'Policy Forms', icon: LayoutTemplate, description: 'Carrier forms, notices and policy packets.', visible: (p) => p.canManageUnderwriting },
    ],
  },
  {
    id: 'rating',
    label: 'Rating & Fees',
    icon: Calculator,
    description: 'Rating plans, charges and bordereaux output.',
    items: [
      { to: '/admin/rating', label: 'Rating Plans', icon: Sliders, description: 'Rating plans and versions by line.', visible: (p) => p.canViewRatingAdmin },
      { to: '/admin/rating/shadow', label: 'Shadow Mode', icon: FlaskConical, description: 'Compare engine results to the spreadsheet before cutover.', visible: (p) => p.canViewRatingAdmin },
      { to: '/admin/fees', label: 'Charges & Fees', icon: Receipt, description: 'Premium charges, taxes and fee rules.', visible: (p) => p.canViewFeesAdmin },
      { to: '/admin/payees', label: 'Payees', icon: HandCoins, description: 'Tax offices, brokers and vendors that fee payables go to.', visible: (p) => p.canManageSystem },
      { to: '/admin/bordereaux-profiles', label: 'Bordereaux Profiles', icon: FileBarChart2, description: 'Bordereaux report profiles.', visible: (p) => p.canViewBordereauxAdmin },
    ],
  },
  {
    id: 'workflow',
    label: 'Workflow & Tasks',
    icon: Workflow,
    description: 'Task types, workflows, automated emails, holidays and escalation.',
    items: [
      { to: '/admin/task-types', label: 'Task Types', icon: ListChecks, description: 'Types of tasks users can be assigned.', visible: (p) => p.canViewTaskAdmin },
      { to: '/admin/workflows', label: 'Workflows', icon: GitMerge, description: 'Workflow templates.', visible: (p) => p.canViewTaskAdmin },
      { to: '/admin/automated-emails', label: 'Automated Emails', icon: Mail, description: 'Emails sent or scheduled by workflows.', visible: (p) => p.canViewTaskAdmin },
      { to: '/admin/holiday-calendar', label: 'Holidays', icon: Calendar, description: 'Holiday calendar for due dates.', visible: (p) => p.canViewTaskAdmin },
      { to: '/admin/escalation-rules', label: 'Escalation', icon: AlertOctagon, description: 'Task escalation rules.', visible: (p) => p.canViewTaskAdmin },
    ],
  },
  {
    id: 'system',
    label: 'System',
    icon: Server,
    description: 'Database, background jobs and AI settings.',
    items: [
      { to: '/admin/database-status', label: 'Database Status', icon: Database, description: 'Live database diagnostics.', visible: (p) => p.canManageSystem },
      { to: '/admin/jobs', label: 'Jobs', icon: Settings2, description: 'Recurring data pulls and operational imports.', visible: (p) => p.canManageSystem },
      { to: '/admin/ai-settings', label: 'AI Settings', icon: Bot, description: 'Approved models for underwriting AI.', visible: (p) => p.canManageSystem },
    ],
  },
]

/** Groups with only the items the current user can see; empty groups are dropped. */
export function visibleAdminGroups(perms: Perms): AdminNavGroup[] {
  return ADMIN_NAV_GROUPS
    .map((g) => ({ ...g, items: g.items.filter((i) => i.visible(perms)) }))
    .filter((g) => g.items.length > 0)
}

/** True when `pathname` is the item's route or one of its sub-routes. */
export function matchesNavPath(to: string, pathname: string): boolean {
  return pathname === to || pathname.startsWith(`${to}/`)
}
