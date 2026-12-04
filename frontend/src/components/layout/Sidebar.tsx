import { useEffect, useState } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import { LayoutDashboard, FileText, Building2, ShieldCheck, UserCheck, Inbox, CheckSquare, AlertOctagon, Receipt, Banknote, ArrowLeftRight, Landmark, Wallet, FileInput, Activity, CalendarCheck, Wifi, BarChart2, FileCheck2, LayoutGrid, ChevronRight } from 'lucide-react'
import { usePermissions } from '@/hooks/usePermissions'
import { visibleAdminGroups, matchesNavPath, type AdminNavGroup } from './adminNav'

const OPEN_GROUPS_KEY = 'sims.sidebar.adminOpenGroups'

function readOpenGroups(): Set<string> {
  try {
    const raw = localStorage.getItem(OPEN_GROUPS_KEY)
    return new Set(raw ? (JSON.parse(raw) as string[]) : [])
  } catch {
    return new Set()
  }
}

function NavItem({ to, label, icon: Icon }: { to: string; label: string; icon: React.ElementType }) {
  return (
    <NavLink
      to={to}
      className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}
    >
      <Icon style={{ width: 14, height: 14, flexShrink: 0, opacity: .85 }} />
      {label}
    </NavLink>
  )
}

function SectionLabel({ children }: { children: React.ReactNode }) {
  return (
    <div style={{
      padding: '14px 10px 4px',
      fontSize: 9.5,
      fontWeight: 700,
      letterSpacing: '.07em',
      textTransform: 'uppercase',
      color: 'var(--ink-4)',
    }}>
      {children}
    </div>
  )
}

function AdminNavGroupItem({ group, open, containsActive, onToggle }: {
  group: AdminNavGroup
  open: boolean
  containsActive: boolean
  onToggle: () => void
}) {
  const Icon = group.icon
  return (
    <>
      <button
        type="button"
        className={`nav-item nav-group${containsActive ? ' contains-active' : ''}`}
        aria-expanded={open}
        onClick={onToggle}
      >
        <Icon style={{ width: 14, height: 14, flexShrink: 0, opacity: .85 }} />
        <span style={{ flex: 1, textAlign: 'left' }}>{group.label}</span>
        <ChevronRight
          style={{ width: 13, height: 13, flexShrink: 0, opacity: .6, transition: 'transform .12s', transform: open ? 'rotate(90deg)' : 'none' }}
        />
      </button>
      {open && (
        <div className="nav-sub">
          {group.items.map((item) => (
            <NavLink
              key={item.to}
              to={item.to}
              className={({ isActive }) => `nav-sub-item${isActive ? ' active' : ''}`}
            >
              {item.label}
            </NavLink>
          ))}
        </div>
      )}
    </>
  )
}

export function Sidebar() {
  const perms = usePermissions()
  const { pathname } = useLocation()
  const adminGroups = visibleAdminGroups(perms)
  const activeGroupId = adminGroups.find((g) => g.items.some((i) => matchesNavPath(i.to, pathname)))?.id
  const [openGroups, setOpenGroups] = useState<Set<string>>(readOpenGroups)

  // Always reveal the group holding the current page, so the active link is visible.
  useEffect(() => {
    if (activeGroupId && !openGroups.has(activeGroupId)) {
      setOpenGroups((prev) => new Set(prev).add(activeGroupId))
    }
  }, [activeGroupId]) // eslint-disable-line react-hooks/exhaustive-deps

  useEffect(() => {
    try { localStorage.setItem(OPEN_GROUPS_KEY, JSON.stringify([...openGroups])) } catch { /* storage unavailable */ }
  }, [openGroups])

  const toggleGroup = (id: string) => {
    setOpenGroups((prev) => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

  return (
    <aside style={{
      width: 'var(--sidebar-w)',
      background: 'var(--surface)',
      borderRight: '1px solid var(--line)',
      display: 'flex',
      flexDirection: 'column',
      flexShrink: 0,
    }}>
      {/* Logo */}
      <div style={{
        padding: '14px 16px',
        borderBottom: '1px solid var(--line)',
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'center',
        minHeight: 'var(--topbar-h)',
      }}>
        <img src="/logo.png" alt="Specialty Market Managers" style={{ height: 32, width: 'auto' }} />
      </div>

      {/* Nav */}
      <nav style={{ flex: 1, padding: '8px 8px', overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: 1 }}>
        <NavItem to="/dashboard" label="Dashboard" icon={LayoutDashboard} />
        {perms.canViewInbox && <NavItem to="/inbox" label="Inbox" icon={Inbox} />}
        <NavItem to="/tasks" label="My Tasks" icon={CheckSquare} />
        {perms.canViewInsureds && <NavItem to="/insureds" label="Insureds" icon={Building2} />}
        {perms.canViewPolicies && <NavItem to="/policies" label="Policies" icon={FileText} />}
        {perms.canViewSubmissions && <NavItem to="/submissions" label="Submissions" icon={FileText} />}
        {perms.canViewClaims && <NavItem to="/claims" label="Claims" icon={AlertOctagon} />}
        {perms.canViewCarriers && <NavItem to="/carriers" label="Carriers" icon={ShieldCheck} />}
        {perms.canViewAgents && <NavItem to="/agents" label="Agents" icon={UserCheck} />}
        {perms.canViewReports && <NavItem to="/reports" label="Reports" icon={BarChart2} />}
        {perms.canViewComplianceDocumentation && <NavItem to="/compliance-documentation" label="Compliance Docs" icon={FileCheck2} />}

        {perms.canViewBilling && (
          <>
            <SectionLabel>Accounting</SectionLabel>
            <NavItem to="/billing/invoices" label="Invoices" icon={Receipt} />
            <NavItem to="/billing/receipts" label="Receipts" icon={Banknote} />
            <NavItem to="/billing/cash-application" label="Cash Application" icon={ArrowLeftRight} />
            <NavItem to="/billing/cash-distribution" label="Cash Distribution" icon={Landmark} />
            <NavItem to="/billing/disbursements" label="Disbursements" icon={Wallet} />
            <NavItem to="/billing/statement-reconciliation" label="Statement Recon" icon={FileInput} />
            <NavItem to="/billing/activity" label="Activity" icon={Activity} />
            <NavItem to="/billing/period-close" label="Period Close" icon={CalendarCheck} />
            <NavItem to="/billing/sync-health" label="Sync Health" icon={Wifi} />
          </>
        )}

        {adminGroups.length > 0 && (
          <>
            <SectionLabel>Admin</SectionLabel>
            <NavLink to="/admin" end className={({ isActive }) => `nav-item${isActive ? ' active' : ''}`}>
              <LayoutGrid style={{ width: 14, height: 14, flexShrink: 0, opacity: .85 }} />
              Admin Home
            </NavLink>
            {adminGroups.map((group) => (
              <AdminNavGroupItem
                key={group.id}
                group={group}
                open={openGroups.has(group.id)}
                containsActive={group.id === activeGroupId}
                onToggle={() => toggleGroup(group.id)}
              />
            ))}
          </>
        )}
      </nav>
    </aside>
  )
}
