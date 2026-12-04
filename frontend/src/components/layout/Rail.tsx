import { Link } from 'react-router-dom'
import type { VisibleArea } from './appNav'

export function Rail({ areas, activeAreaId }: { areas: VisibleArea[]; activeAreaId: string | undefined }) {
  return (
    <nav
      aria-label="Main areas"
      style={{
        width: 'var(--rail-w)',
        background: 'var(--surface)',
        borderRight: '1px solid var(--line)',
        display: 'flex',
        flexDirection: 'column',
        alignItems: 'center',
        flexShrink: 0,
      }}
    >
      <div style={{
        minHeight: 'var(--topbar-h)',
        width: '100%',
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        borderBottom: '1px solid var(--line)',
      }}>
        <img src="/smm-symbol.png" alt="Specialty Market Managers" style={{ height: 26, width: 'auto' }} />
      </div>
      <div style={{ padding: 6, width: '100%', display: 'flex', flexDirection: 'column', gap: 4 }}>
        {areas.map((area) => {
          const Icon = area.icon
          const active = area.id === activeAreaId
          return (
            <Link
              key={area.id}
              to={area.landing}
              className={`rail-item${active ? ' active' : ''}`}
              aria-current={active ? 'true' : undefined}
              title={area.label}
            >
              <Icon />
              <span>{area.label}</span>
            </Link>
          )
        })}
      </div>
    </nav>
  )
}
