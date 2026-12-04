import { Suspense, useEffect, useState } from 'react'
import { Outlet, useLocation } from 'react-router-dom'
import { Sidebar } from './Sidebar'
import { Rail } from './Rail'
import { visibleAreas, areaForPath, type AppAreaId } from './appNav'
import { usePermissions } from '@/hooks/usePermissions'
import { Topbar } from './Topbar'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { ErrorBoundary } from '@/components/common/ErrorBoundary'

export function AppLayout() {
  const location = useLocation()
  const perms = usePermissions()
  const areas = visibleAreas(perms)
  // Rail selection follows the route; on a page outside every area, keep the last area.
  const routeAreaId = areaForPath(areas, location.pathname)?.id
  const [lastAreaId, setLastAreaId] = useState<AppAreaId>('home')
  useEffect(() => {
    if (routeAreaId) setLastAreaId(routeAreaId)
  }, [routeAreaId])
  const activeArea = areas.find((a) => a.id === (routeAreaId ?? lastAreaId)) ?? areas[0]
  return (
    <div className="flex h-screen" style={{ background: 'var(--bg)' }}>
      <Rail areas={areas} activeAreaId={activeArea?.id} />
      <Sidebar area={activeArea} />
      <div className="flex-1 flex flex-col min-w-0">
        <Topbar />
        <main
          className="flex-1 overflow-auto"
          style={{ padding: 'var(--container-pad)' }}
        >
          <ErrorBoundary resetKey={location.pathname}>
            <Suspense fallback={<div className="flex items-center justify-center h-full"><LoadingSpinner /></div>}>
              <Outlet />
            </Suspense>
          </ErrorBoundary>
        </main>
      </div>
    </div>
  )
}
