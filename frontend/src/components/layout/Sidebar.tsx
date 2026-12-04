import { useEffect, useState } from 'react'
import { NavLink, useLocation } from 'react-router-dom'
import { LayoutGrid, ChevronRight } from 'lucide-react'
import { usePermissions } from '@/hooks/usePermissions'
import { visibleAdminGroups, matchesNavPath, type AdminNavGroup } from './adminNav'
import type { VisibleArea } from './appNav'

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

// Shows only the menu of the area selected in the left rail.
export function Sidebar({ area }: { area: VisibleArea | undefined }) {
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
      {/* Area title — lines up with the topbar */}
      <div style={{
        padding: '0 16px',
        borderBottom: '1px solid var(--line)',
        display: 'flex',
        alignItems: 'center',
        minHeight: 'var(--topbar-h)',
        fontSize: 13,
        fontWeight: 600,
        color: 'var(--ink)',
      }}>
        {area?.label}
      </div>

      {/* Nav */}
      <nav aria-label={area ? `${area.label} menu` : undefined} style={{ flex: 1, padding: '8px 8px', overflowY: 'auto', display: 'flex', flexDirection: 'column', gap: 1 }}>
        {area?.id === 'admin' ? (
          <>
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
        ) : (
          area?.items.map((item) => <NavItem key={item.to} to={item.to} label={item.label} icon={item.icon} />)
        )}
      </nav>
    </aside>
  )
}
