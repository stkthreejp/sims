import { Link } from 'react-router-dom'
import { ShieldCheck } from 'lucide-react'
import { PageHeader } from '@/components/common/PageHeader'
import { EmptyState } from '@/components/common/EmptyState'
import { usePermissions } from '@/hooks/usePermissions'
import { visibleAdminGroups } from '@/components/layout/adminNav'

// Admin landing page: one card per admin area, listing only the pages the
// current user can open. Shares its grouping with the sidebar (adminNav.ts).
export function AdminHomePage() {
  const perms = usePermissions()
  const groups = visibleAdminGroups(perms)

  return (
    <div className="p-6">
      <PageHeader title="Admin" subtitle="Setup and configuration, grouped by area" />

      {groups.length === 0 ? (
        <div className="sd-card">
          <EmptyState icon={ShieldCheck} title="No admin areas available" description="Your role does not include any admin pages." />
        </div>
      ) : (
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(320px, 1fr))', gap: 18, alignItems: 'start' }}>
          {groups.map((group) => {
            const GroupIcon = group.icon
            return (
              <section key={group.id} className="sd-card">
                <div className="sd-card-head">
                  <div>
                    <h3>
                      <GroupIcon style={{ width: 15, height: 15, color: 'var(--accent)' }} />
                      {group.label}
                    </h3>
                    <p style={{ margin: '3px 0 0', fontSize: 12, color: 'var(--ink-3)' }}>{group.description}</p>
                  </div>
                </div>
                <div style={{ padding: '6px 8px' }}>
                  {group.items.map((item) => {
                    const ItemIcon = item.icon
                    return (
                      <Link key={item.to} to={item.to} className="admin-home-link">
                        <ItemIcon style={{ width: 14, height: 14, flexShrink: 0, marginTop: 2, color: 'var(--ink-3)' }} />
                        <span>
                          <span style={{ display: 'block', fontSize: 13, fontWeight: 500, color: 'var(--ink)' }}>{item.label}</span>
                          <span style={{ display: 'block', fontSize: 12, color: 'var(--ink-3)' }}>{item.description}</span>
                        </span>
                      </Link>
                    )
                  })}
                </div>
              </section>
            )
          })}
        </div>
      )}
    </div>
  )
}
