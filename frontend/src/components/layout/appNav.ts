import type { LucideIcon } from 'lucide-react'
import {
  Home, Briefcase, Calculator, Settings,
  LayoutDashboard, FileText, Building2, ShieldCheck, UserCheck, Inbox, CheckSquare, AlertOctagon, Receipt,
  Banknote, ArrowLeftRight, Landmark, Wallet, FileInput, Activity, CalendarCheck, Wifi, Link2, BarChart2, FileCheck2,
} from 'lucide-react'
import type { usePermissions } from '@/hooks/usePermissions'
import { visibleAdminGroups, matchesNavPath } from './adminNav'

type Perms = ReturnType<typeof usePermissions>

export interface AppNavItem {
  to: string
  label: string
  icon: LucideIcon
  visible: (p: Perms) => boolean
}

export type AppAreaId = 'home' | 'underwriting' | 'accounting' | 'admin'

export interface AppArea {
  id: AppAreaId
  label: string
  icon: LucideIcon
  /** Flat menu shown in the sidebar. Admin uses its grouped menu from adminNav.ts instead. */
  items: AppNavItem[]
  /** Extra route prefixes that belong to this area but have no menu entry (e.g. quote pages). */
  alsoMatches?: string[]
}

// Main areas shown in the left rail. The sidebar shows only the selected area's menu.
// Visibility rules mirror the route guards in App.tsx — keep them in sync.
export const APP_AREAS: AppArea[] = [
  {
    id: 'home',
    label: 'Home',
    icon: Home,
    items: [
      { to: '/dashboard', label: 'Dashboard', icon: LayoutDashboard, visible: () => true },
      { to: '/inbox', label: 'Inbox', icon: Inbox, visible: (p) => p.canViewInbox },
      { to: '/tasks', label: 'My Tasks', icon: CheckSquare, visible: () => true },
      { to: '/reports', label: 'Reports', icon: BarChart2, visible: (p) => p.canViewReports },
    ],
  },
  {
    id: 'underwriting',
    label: 'Underwriting',
    icon: Briefcase,
    items: [
      { to: '/insureds', label: 'Insureds', icon: Building2, visible: (p) => p.canViewInsureds },
      { to: '/policies', label: 'Policies', icon: FileText, visible: (p) => p.canViewPolicies },
      { to: '/submissions', label: 'Submissions', icon: FileText, visible: (p) => p.canViewSubmissions },
      { to: '/claims', label: 'Claims', icon: AlertOctagon, visible: (p) => p.canViewClaims },
      { to: '/carriers', label: 'Carriers', icon: ShieldCheck, visible: (p) => p.canViewCarriers },
      { to: '/agents', label: 'Agents', icon: UserCheck, visible: (p) => p.canViewAgents },
      { to: '/compliance-documentation', label: 'Compliance Docs', icon: FileCheck2, visible: (p) => p.canViewComplianceDocumentation },
    ],
    alsoMatches: ['/quotes'],
  },
  {
    id: 'accounting',
    label: 'Accounting',
    icon: Calculator,
    items: [
      { to: '/billing/invoices', label: 'Invoices', icon: Receipt, visible: (p) => p.canViewBilling },
      { to: '/billing/receipts', label: 'Receipts', icon: Banknote, visible: (p) => p.canViewBilling },
      { to: '/billing/cash-application', label: 'Cash Application', icon: ArrowLeftRight, visible: (p) => p.canViewBilling },
      { to: '/billing/cash-distribution', label: 'Cash Distribution', icon: Landmark, visible: (p) => p.canViewBilling },
      { to: '/billing/disbursements', label: 'Disbursements', icon: Wallet, visible: (p) => p.canViewBilling },
      { to: '/billing/statement-reconciliation', label: 'Statement Recon', icon: FileInput, visible: (p) => p.canViewBilling },
      { to: '/billing/activity', label: 'Activity', icon: Activity, visible: (p) => p.canViewBilling },
      { to: '/billing/period-close', label: 'Period Close', icon: CalendarCheck, visible: (p) => p.canViewBilling },
      { to: '/billing/sync-health', label: 'Sync Health', icon: Wifi, visible: (p) => p.canViewBilling },
      { to: '/billing/xero-account-map', label: 'Xero Account Map', icon: Link2, visible: (p) => p.canViewBilling },
    ],
    alsoMatches: ['/billing'],
  },
  {
    id: 'admin',
    label: 'Admin',
    icon: Settings,
    items: [],
    alsoMatches: ['/admin'],
  },
]

export interface VisibleArea extends AppArea {
  /** Where clicking the rail icon goes: the area's first page the user can see. */
  landing: string
  /** Every route prefix that selects this area. */
  paths: string[]
}

/** Areas the current user can see, with only their visible menu items. */
export function visibleAreas(perms: Perms): VisibleArea[] {
  return APP_AREAS.flatMap((area): VisibleArea[] => {
    if (area.id === 'admin') {
      const groups = visibleAdminGroups(perms)
      if (groups.length === 0) return []
      const paths = groups.flatMap((g) => g.items.map((i) => i.to))
      return [{ ...area, landing: '/admin', paths: [...paths, ...(area.alsoMatches ?? [])] }]
    }
    const items = area.items.filter((i) => i.visible(perms))
    if (items.length === 0) return []
    return [{ ...area, items, landing: items[0].to, paths: [...items.map((i) => i.to), ...(area.alsoMatches ?? [])] }]
  })
}

/** The area that owns `pathname`, or undefined for routes outside every area. */
export function areaForPath(areas: VisibleArea[], pathname: string): VisibleArea | undefined {
  return areas.find((a) => a.paths.some((p) => matchesNavPath(p, pathname)))
}
