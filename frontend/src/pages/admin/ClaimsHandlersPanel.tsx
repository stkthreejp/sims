import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, LifeBuoy, Link2, Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'
import { claimsHandlersApi } from '@/api/claimsHandlers.api'
import { Drawer } from '@/components/common/Drawer'
import { getApiErrorMessage } from '@/lib/apiError'
import { US_STATES } from '@/constants/usStates'
import { ACTIVE_LOBS, LOB_LABELS, type PolicyLineOfBusiness } from '@/types/quote.types'
import type {
  ClaimsHandler,
  ClaimsHandlerAssignment,
  ClaimsHandlerAssignmentUpsert,
  ClaimsHandlerUpsert,
} from '@/types/claimsHandler.types'

interface Option {
  id: string
  name: string
}

interface ClaimsHandlersPanelProps {
  programs: Option[]
  carriers: Option[]
}

const emptyHandler = (): ClaimsHandlerUpsert => ({ name: '', isActive: true })
const emptyAssignment = (claimsHandlerId = ''): ClaimsHandlerAssignmentUpsert => ({ claimsHandlerId, isActive: true })

const blankToNull = (value?: string | null) => (value && value.trim() ? value.trim() : null)

const inputClass = 'w-full border rounded px-2 py-1.5 text-sm'

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="block space-y-1">
      <span className="text-xs font-medium text-slate-600">{label}</span>
      {children}
    </label>
  )
}

export const CLAIMS_HANDLERS_QUERY_KEY = ['claims-handlers']

/**
 * Claims handlers (TPAs) and where each one applies. Proposal and policy templates read the
 * assigned handler through {{Claims.*}} merge fields, so claims wording is never hard-coded.
 */
export function ClaimsHandlersPanel({ programs, carriers }: ClaimsHandlersPanelProps) {
  const queryClient = useQueryClient()
  const { data: handlers = [] } = useQuery({
    queryKey: CLAIMS_HANDLERS_QUERY_KEY,
    queryFn: () => claimsHandlersApi.getAll(true),
  })

  const [handlerForm, setHandlerForm] = useState<ClaimsHandlerUpsert>(emptyHandler())
  const [editingHandlerId, setEditingHandlerId] = useState<string | null>(null)
  const [handlerDrawerOpen, setHandlerDrawerOpen] = useState(false)

  const [assignmentForm, setAssignmentForm] = useState<ClaimsHandlerAssignmentUpsert>(emptyAssignment())
  const [editingAssignmentId, setEditingAssignmentId] = useState<string | null>(null)
  const [assignmentDrawerOpen, setAssignmentDrawerOpen] = useState(false)

  const invalidate = () => queryClient.invalidateQueries({ queryKey: CLAIMS_HANDLERS_QUERY_KEY })

  const saveHandler = useMutation({
    mutationFn: () => {
      const payload: ClaimsHandlerUpsert = {
        ...handlerForm,
        name: handlerForm.name.trim(),
        contactName: blankToNull(handlerForm.contactName),
        phone: blankToNull(handlerForm.phone),
        tollFreePhone: blankToNull(handlerForm.tollFreePhone),
        fax: blankToNull(handlerForm.fax),
        email: blankToNull(handlerForm.email),
        website: blankToNull(handlerForm.website),
        addressLine1: blankToNull(handlerForm.addressLine1),
        addressLine2: blankToNull(handlerForm.addressLine2),
        city: blankToNull(handlerForm.city),
        state: blankToNull(handlerForm.state),
        zipCode: blankToNull(handlerForm.zipCode),
        reportingInstructions: blankToNull(handlerForm.reportingInstructions),
        notes: blankToNull(handlerForm.notes),
      }
      return editingHandlerId ? claimsHandlersApi.update(editingHandlerId, payload) : claimsHandlersApi.create(payload)
    },
    onSuccess: () => {
      invalidate()
      setHandlerDrawerOpen(false)
      toast.success('Claims handler saved')
    },
    onError: (e: unknown) => toast.error(getApiErrorMessage(e, 'Claims handler could not be saved')),
  })

  const deleteHandler = useMutation({
    mutationFn: (id: string) => claimsHandlersApi.delete(id),
    onSuccess: () => {
      invalidate()
      toast.success('Claims handler removed')
    },
    onError: (e: unknown) => toast.error(getApiErrorMessage(e, 'Claims handler could not be removed')),
  })

  const saveAssignment = useMutation({
    mutationFn: () => {
      const payload: ClaimsHandlerAssignmentUpsert = {
        ...assignmentForm,
        programConfigurationId: blankToNull(assignmentForm.programConfigurationId),
        carrierId: blankToNull(assignmentForm.carrierId),
        lineOfBusiness: assignmentForm.lineOfBusiness || null,
        state: blankToNull(assignmentForm.state),
        effectiveDate: blankToNull(assignmentForm.effectiveDate),
        expirationDate: blankToNull(assignmentForm.expirationDate),
        notes: blankToNull(assignmentForm.notes),
      }
      return editingAssignmentId
        ? claimsHandlersApi.updateAssignment(editingAssignmentId, payload)
        : claimsHandlersApi.createAssignment(payload)
    },
    onSuccess: () => {
      invalidate()
      setAssignmentDrawerOpen(false)
      toast.success('Assignment saved')
    },
    onError: (e: unknown) => toast.error(getApiErrorMessage(e, 'Assignment could not be saved')),
  })

  const deleteAssignment = useMutation({
    mutationFn: (id: string) => claimsHandlersApi.deleteAssignment(id),
    onSuccess: () => {
      invalidate()
      toast.success('Assignment removed')
    },
    onError: (e: unknown) => toast.error(getApiErrorMessage(e, 'Assignment could not be removed')),
  })

  const startNewHandler = () => {
    setEditingHandlerId(null)
    setHandlerForm(emptyHandler())
    setHandlerDrawerOpen(true)
  }

  const editHandler = (handler: ClaimsHandler) => {
    const { id, assignments: _assignments, ...rest } = handler
    setEditingHandlerId(id)
    setHandlerForm(rest)
    setHandlerDrawerOpen(true)
  }

  const startNewAssignment = (claimsHandlerId = '') => {
    setEditingAssignmentId(null)
    setAssignmentForm(emptyAssignment(claimsHandlerId))
    setAssignmentDrawerOpen(true)
  }

  const editAssignment = (assignment: ClaimsHandlerAssignment) => {
    setEditingAssignmentId(assignment.id)
    setAssignmentForm({
      claimsHandlerId: assignment.claimsHandlerId,
      programConfigurationId: assignment.programConfigurationId ?? '',
      carrierId: assignment.carrierId ?? '',
      lineOfBusiness: assignment.lineOfBusiness ?? null,
      state: assignment.state ?? '',
      isActive: assignment.isActive,
      effectiveDate: assignment.effectiveDate ?? '',
      expirationDate: assignment.expirationDate ?? '',
      notes: assignment.notes ?? '',
    })
    setAssignmentDrawerOpen(true)
  }

  const setHandlerField = (field: keyof ClaimsHandlerUpsert) => (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement | HTMLSelectElement>) =>
    setHandlerForm((f) => ({ ...f, [field]: e.target.value }))

  const scopeLabel = (a: ClaimsHandlerAssignment) => [
    a.programName ?? 'Any program',
    a.carrierName ?? 'Any carrier',
    a.lineOfBusiness ? LOB_LABELS[a.lineOfBusiness] : 'Any line',
    a.state ?? 'Any state',
  ].join(' / ')

  const contactLine = (h: ClaimsHandler) => [h.phone ?? h.tollFreePhone, h.email].filter(Boolean).join(' · ') || 'No contact details yet'

  const assignmentDestination = [
    programs.find((p) => p.id === assignmentForm.programConfigurationId)?.name ?? 'Any program',
    carriers.find((c) => c.id === assignmentForm.carrierId)?.name ?? 'Any carrier',
    assignmentForm.lineOfBusiness ? LOB_LABELS[assignmentForm.lineOfBusiness] : 'Any line',
    assignmentForm.state || 'Any state',
  ].join(' › ')

  return (
    <div className="space-y-6">
      <section className="bg-white border rounded-lg">
        <div className="px-4 py-3 border-b flex items-center gap-2">
          <LifeBuoy className="h-4 w-4 text-slate-400" />
          <div>
            <h2 className="text-sm font-semibold text-slate-800">Claims Handlers (TPAs)</h2>
            <p className="text-xs text-slate-500">Templates show the assigned handler through {'{{Claims.*}}'} tags. The most specific assignment wins: program, then carrier, then line, then state.</p>
          </div>
          <button type="button" onClick={startNewHandler} className="ml-auto inline-flex items-center gap-1 rounded bg-blue-600 px-3 py-1.5 text-xs font-medium text-white hover:bg-blue-700">
            <Plus className="h-3.5 w-3.5" /> New handler
          </button>
        </div>
        <div className="p-4 space-y-3">
          {handlers.length === 0 && <p className="text-sm text-slate-400">No claims handlers yet. Add Sedgwick, Davies, IPG and the rest, then assign each to its programs.</p>}
          {handlers.map((handler) => (
            <div key={handler.id} className="border rounded-lg">
              <div className="px-4 py-3 flex items-start gap-3">
                <div className="min-w-0">
                  <p className="font-medium text-slate-800">
                    {handler.name}
                    {!handler.isActive && <span className="ml-2 px-1.5 py-0.5 rounded bg-slate-100 text-slate-500 text-xs">Inactive</span>}
                  </p>
                  <p className="text-xs text-slate-500">{contactLine(handler)}</p>
                  {(handler.addressLine1 || handler.city) && (
                    <p className="text-xs text-slate-400">{[handler.addressLine1, handler.addressLine2, handler.city, [handler.state, handler.zipCode].filter(Boolean).join(' ')].filter(Boolean).join(', ')}</p>
                  )}
                </div>
                <div className="ml-auto flex items-center gap-2 shrink-0">
                  <button onClick={() => startNewAssignment(handler.id)} className="inline-flex items-center gap-1 rounded border border-slate-300 px-2 py-1 text-xs text-slate-700 hover:bg-slate-50" title="Assign to a program">
                    <Link2 className="h-3.5 w-3.5" /> Assign
                  </button>
                  <button onClick={() => editHandler(handler)} className="sims-icon-btn hover:text-sky-600" title="Edit handler">
                    <Pencil className="h-3.5 w-3.5" />
                  </button>
                  <button
                    onClick={() => { if (confirm(`Remove ${handler.name}?`)) deleteHandler.mutate(handler.id) }}
                    className="sims-icon-btn hover:text-red-600"
                    title="Remove handler"
                  >
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                </div>
              </div>
              {handler.assignments.length > 0 && (
                <table className="w-full text-sm border-t">
                  <tbody className="divide-y">
                    {handler.assignments.map((assignment) => (
                      <tr key={assignment.id} className="hover:bg-slate-50">
                        <td className="px-4 py-2 text-slate-700">{scopeLabel(assignment)}</td>
                        <td className="px-4 py-2 text-xs text-slate-500">
                          {assignment.effectiveDate || assignment.expirationDate ? `${assignment.effectiveDate ?? '…'} to ${assignment.expirationDate ?? 'open'}` : 'All dates'}
                        </td>
                        <td className="px-4 py-2 text-xs">
                          {assignment.isActive ? <span className="px-1.5 py-0.5 rounded bg-emerald-100 text-emerald-700 font-medium">Active</span> : <span className="px-1.5 py-0.5 rounded bg-slate-100 text-slate-500">Inactive</span>}
                        </td>
                        <td className="px-4 py-2 text-right">
                          <div className="flex items-center justify-end gap-2">
                            <button onClick={() => editAssignment(assignment)} className="sims-icon-btn hover:text-sky-600" title="Edit assignment">
                              <Pencil className="h-3.5 w-3.5" />
                            </button>
                            <button
                              onClick={() => { if (confirm('Remove this assignment?')) deleteAssignment.mutate(assignment.id) }}
                              className="sims-icon-btn hover:text-red-600"
                              title="Remove assignment"
                            >
                              <Trash2 className="h-3.5 w-3.5" />
                            </button>
                          </div>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          ))}
        </div>
      </section>

      <Drawer
        open={handlerDrawerOpen}
        onClose={() => setHandlerDrawerOpen(false)}
        title={editingHandlerId ? `Edit claims handler · ${handlerForm.name}` : 'New claims handler'}
        destination="Claims Handlers"
        footer={
          <>
            <button type="button" onClick={() => setHandlerDrawerOpen(false)} className="inline-flex items-center justify-center rounded border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50">
              Cancel
            </button>
            <button onClick={() => saveHandler.mutate()} disabled={saveHandler.isPending || !handlerForm.name.trim()} className="inline-flex items-center gap-1.5 px-3 py-2 bg-blue-600 text-white text-sm rounded disabled:opacity-50">
              <Check className="h-4 w-4" /> Save handler
            </button>
          </>
        }
      >
        <Field label="Name (as printed on the proposal)">
          <input value={handlerForm.name} onChange={setHandlerField('name')} className={inputClass} placeholder="Sedgwick Claims Management Services, Inc." />
        </Field>
        <Field label="Contact person">
          <input value={handlerForm.contactName ?? ''} onChange={setHandlerField('contactName')} className={inputClass} />
        </Field>
        <div className="grid grid-cols-2 gap-2">
          <Field label="Phone"><input value={handlerForm.phone ?? ''} onChange={setHandlerField('phone')} className={inputClass} /></Field>
          <Field label="Toll-free phone"><input value={handlerForm.tollFreePhone ?? ''} onChange={setHandlerField('tollFreePhone')} className={inputClass} /></Field>
          <Field label="Email"><input value={handlerForm.email ?? ''} onChange={setHandlerField('email')} className={inputClass} /></Field>
          <Field label="Fax"><input value={handlerForm.fax ?? ''} onChange={setHandlerField('fax')} className={inputClass} /></Field>
        </div>
        <Field label="Website"><input value={handlerForm.website ?? ''} onChange={setHandlerField('website')} className={inputClass} /></Field>
        <Field label="Address line 1"><input value={handlerForm.addressLine1 ?? ''} onChange={setHandlerField('addressLine1')} className={inputClass} /></Field>
        <Field label="Address line 2"><input value={handlerForm.addressLine2 ?? ''} onChange={setHandlerField('addressLine2')} className={inputClass} /></Field>
        <div className="grid grid-cols-3 gap-2">
          <Field label="City"><input value={handlerForm.city ?? ''} onChange={setHandlerField('city')} className={inputClass} /></Field>
          <Field label="State">
            <select value={handlerForm.state ?? ''} onChange={setHandlerField('state')} className={inputClass}>
              <option value="" />
              {US_STATES.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </Field>
          <Field label="ZIP"><input value={handlerForm.zipCode ?? ''} onChange={setHandlerField('zipCode')} className={inputClass} /></Field>
        </div>
        <Field label="Reporting instructions ({{Claims.ReportingInstructions}})">
          <textarea value={handlerForm.reportingInstructions ?? ''} onChange={setHandlerField('reportingInstructions')} className={inputClass} rows={3} />
        </Field>
        <Field label="Internal notes">
          <textarea value={handlerForm.notes ?? ''} onChange={setHandlerField('notes')} className={inputClass} rows={2} />
        </Field>
        <label className="flex items-center gap-2 text-sm text-slate-600">
          <input type="checkbox" checked={handlerForm.isActive} onChange={(e) => setHandlerForm((f) => ({ ...f, isActive: e.target.checked }))} />
          Active
        </label>
      </Drawer>

      <Drawer
        open={assignmentDrawerOpen}
        onClose={() => setAssignmentDrawerOpen(false)}
        title={editingAssignmentId ? 'Edit claims handler assignment' : 'Assign claims handler'}
        destination={assignmentDestination}
        footer={
          <>
            <button type="button" onClick={() => setAssignmentDrawerOpen(false)} className="inline-flex items-center justify-center rounded border border-slate-300 bg-white px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50">
              Cancel
            </button>
            <button onClick={() => saveAssignment.mutate()} disabled={saveAssignment.isPending || !assignmentForm.claimsHandlerId} className="inline-flex items-center gap-1.5 px-3 py-2 bg-blue-600 text-white text-sm rounded disabled:opacity-50">
              <Check className="h-4 w-4" /> Save assignment
            </button>
          </>
        }
      >
        <Field label="Claims handler">
          <select value={assignmentForm.claimsHandlerId} onChange={(e) => setAssignmentForm((f) => ({ ...f, claimsHandlerId: e.target.value }))} className={inputClass}>
            <option value="">Select handler</option>
            {handlers.map((h) => <option key={h.id} value={h.id}>{h.name}</option>)}
          </select>
        </Field>
        <Field label="Program">
          <select value={assignmentForm.programConfigurationId ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, programConfigurationId: e.target.value }))} className={inputClass}>
            <option value="">Any program</option>
            {programs.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </Field>
        <Field label="Carrier">
          <select value={assignmentForm.carrierId ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, carrierId: e.target.value }))} className={inputClass}>
            <option value="">Any carrier</option>
            {carriers.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </select>
        </Field>
        <div className="grid grid-cols-2 gap-2">
          <Field label="Line of business">
            <select value={assignmentForm.lineOfBusiness ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, lineOfBusiness: (e.target.value || null) as PolicyLineOfBusiness | null }))} className={inputClass}>
              <option value="">Any line</option>
              {ACTIVE_LOBS.map((lob) => <option key={lob} value={lob}>{LOB_LABELS[lob]}</option>)}
            </select>
          </Field>
          <Field label="State">
            <select value={assignmentForm.state ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, state: e.target.value }))} className={inputClass}>
              <option value="">Any state</option>
              {US_STATES.map((s) => <option key={s} value={s}>{s}</option>)}
            </select>
          </Field>
          <Field label="Effective (optional)">
            <input type="date" value={assignmentForm.effectiveDate ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, effectiveDate: e.target.value }))} className={inputClass} />
          </Field>
          <Field label="Expires (optional)">
            <input type="date" value={assignmentForm.expirationDate ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, expirationDate: e.target.value }))} className={inputClass} />
          </Field>
        </div>
        <Field label="Notes">
          <textarea value={assignmentForm.notes ?? ''} onChange={(e) => setAssignmentForm((f) => ({ ...f, notes: e.target.value }))} className={inputClass} rows={2} />
        </Field>
        <label className="flex items-center gap-2 text-sm text-slate-600">
          <input type="checkbox" checked={assignmentForm.isActive} onChange={(e) => setAssignmentForm((f) => ({ ...f, isActive: e.target.checked }))} />
          Active
        </label>
      </Drawer>
    </div>
  )
}
