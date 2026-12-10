import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { tasksApi } from '@/api/tasks.api'
import { usersApi } from '@/api/users.api'
import { Drawer } from '@/components/common/Drawer'
import { usePermissions } from '@/hooks/usePermissions'
import { useAuthStore } from '@/store/authStore'
import { getApiErrorMessage } from '@/lib/apiError'

function todayLocal() {
  const d = new Date()
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
}

/**
 * Out-of-office: while a period is active, the covering person sees the away person's
 * tasks in their own queue, and tasks reassigned to the away person go to the cover instead.
 */
export function OutOfOfficeDrawer({ open, onClose }: { open: boolean; onClose: () => void }) {
  const qc = useQueryClient()
  const me = useAuthStore((s) => s.user)
  const { canManageUsers } = usePermissions()

  const [userId, setUserId] = useState('')
  const [delegateToUserId, setDelegateToUserId] = useState('')
  const [start, setStart] = useState(todayLocal())
  const [end, setEnd] = useState('')

  const { data: delegations = [] } = useQuery({
    queryKey: ['tasks', 'delegations', canManageUsers],
    queryFn: () => tasksApi.getDelegations(canManageUsers),
    enabled: open,
  })
  const { data: usersData } = useQuery({
    queryKey: ['users', { pageSize: 100 }],
    queryFn: () => usersApi.getAll({ pageSize: 100 }),
    enabled: open,
  })
  const users = usersData?.items ?? []
  const awayUserId = userId || me?.id || ''

  const reset = () => { setUserId(''); setDelegateToUserId(''); setStart(todayLocal()); setEnd('') }

  const { mutate: create, isPending: creating } = useMutation({
    mutationFn: () => tasksApi.createDelegation({
      userId: userId || undefined,
      delegateToUserId,
      // Whole local days: from the start of the first day to the end of the last.
      startDate: new Date(`${start}T00:00:00`).toISOString(),
      endDate: new Date(`${end}T23:59:59`).toISOString(),
    }),
    onSuccess: () => {
      toast.success('Out-of-office saved')
      qc.invalidateQueries({ queryKey: ['tasks'] })
      reset()
    },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not save out-of-office')),
  })

  const { mutate: endIt } = useMutation({
    mutationFn: (id: string) => tasksApi.endDelegation(id),
    onSuccess: () => { toast.success('Out-of-office ended'); qc.invalidateQueries({ queryKey: ['tasks'] }) },
    onError: (err) => toast.error(getApiErrorMessage(err, 'Could not end out-of-office')),
  })

  const canSave = !!delegateToUserId && !!start && !!end && end >= start && delegateToUserId !== awayUserId

  return (
    <Drawer
      open={open}
      onClose={() => { reset(); onClose() }}
      title="Out of office"
      destination="Forward tasks to someone while you're away"
      footer={
        <>
          <button onClick={() => { reset(); onClose() }} className="sd-btn outline">Close</button>
          <button disabled={!canSave || creating} onClick={() => create()} className="sd-btn primary">Save</button>
        </>
      }
    >
      <div className="space-y-5">
        <div className="space-y-2">
          <p className="sims-field-label">Current and upcoming</p>
          {delegations.length === 0 ? (
            <p className="text-sm text-slate-500">No out-of-office periods set.</p>
          ) : (
            <ul className="space-y-2">
              {delegations.map((d) => (
                <li key={d.id} className="flex items-center justify-between gap-3 rounded-lg border px-3 py-2 text-sm">
                  <div>
                    <p className="font-medium text-slate-800">
                      {d.userName ?? 'Someone'} → {d.delegateToUserName ?? 'Someone'}
                      {d.isCurrent && <span className="ml-2 rounded-full bg-green-50 px-2 py-0.5 text-xs text-green-700">Active</span>}
                    </p>
                    <p className="text-xs text-slate-500">
                      {new Date(d.startDate).toLocaleDateString()} – {new Date(d.endDate).toLocaleDateString()}
                    </p>
                  </div>
                  {(d.userId === me?.id || canManageUsers) && (
                    <button onClick={() => { if (confirm('End this out-of-office period now?')) endIt(d.id) }} className="sd-btn ghost sm">End</button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </div>

        <div className="space-y-3 border-t pt-4">
          <p className="sims-field-label">Add a period</p>
          {canManageUsers && (
            <div>
              <label className="sims-field-label">Whose tasks</label>
              <select value={userId} onChange={(e) => setUserId(e.target.value)} className="sims-select">
                <option value="">Me</option>
                {users.filter((u) => u.id !== me?.id).map((u) => <option key={u.id} value={u.id}>{u.fullName}</option>)}
              </select>
            </div>
          )}
          <div>
            <label className="sims-field-label">Forward to *</label>
            <select value={delegateToUserId} onChange={(e) => setDelegateToUserId(e.target.value)} className="sims-select">
              <option value="">— Select user —</option>
              {users.filter((u) => u.id !== awayUserId).map((u) => <option key={u.id} value={u.id}>{u.fullName}</option>)}
            </select>
          </div>
          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="sims-field-label">First day away *</label>
              <input type="date" value={start} onChange={(e) => setStart(e.target.value)} className="sims-input" />
            </div>
            <div>
              <label className="sims-field-label">Last day away *</label>
              <input type="date" value={end} min={start} onChange={(e) => setEnd(e.target.value)} className="sims-input" />
            </div>
          </div>
          <p className="text-xs text-slate-500">
            While it's active, the person covering sees these tasks in their own queue, and anything reassigned to the person away goes to them instead.
          </p>
        </div>
      </div>
    </Drawer>
  )
}
