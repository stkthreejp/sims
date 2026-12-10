import { useEffect, useState } from 'react'
import { useMutation, useQuery } from '@tanstack/react-query'
import { Paperclip, Send, XCircle } from 'lucide-react'
import { toast } from 'sonner'
import { Drawer } from '@/components/common/Drawer'
import { LoadingSpinner } from '@/components/common/LoadingSpinner'
import { outboundCommunicationsApi } from '@/api/outboundCommunications.api'
import { getApiErrorMessage } from '@/lib/apiError'

/**
 * Review an email (usually a draft built by a workflow email rule): check and adjust the
 * recipients and subject, see the body and attachments, then send it or discard it.
 */
export function EmailDraftReviewDrawer({
  communicationId,
  onClose,
  onChanged,
}: {
  communicationId: string | null
  onClose: () => void
  onChanged?: () => void
}) {
  const { data: email, isLoading, refetch } = useQuery({
    queryKey: ['outbound-communication', communicationId],
    queryFn: () => outboundCommunicationsApi.getById(communicationId!),
    enabled: !!communicationId,
  })

  const [to, setTo] = useState('')
  const [cc, setCc] = useState('')
  const [subject, setSubject] = useState('')

  useEffect(() => {
    if (!email) return
    setTo(email.toAddress)
    setCc(email.ccAddresses ?? '')
    setSubject(email.subject)
  }, [email])

  const editable = email?.status === 'Draft' || email?.status === 'Failed'
  const dirty = !!email && (to !== email.toAddress || cc !== (email.ccAddresses ?? '') || subject !== email.subject)

  const saveEdits = async () => {
    if (!email || !dirty || email.status !== 'Draft') return
    await outboundCommunicationsApi.updateDraft(email.id, {
      policyTransactionId: email.policyTransactionId ?? undefined,
      purpose: email.purpose,
      toAddress: to.trim(),
      toName: to.trim() === email.toAddress ? email.toName ?? undefined : undefined,
      ccAddresses: cc.trim() || undefined,
      bccAddresses: email.bccAddresses ?? undefined,
      fromAddress: email.fromAddress,
      fromName: email.fromName ?? undefined,
      senderType: email.senderType,
      subject: subject.trim(),
      bodyHtml: email.bodyHtml,
      attachmentIds: email.attachments.map((a) => a.attachmentId),
    })
  }

  const send = useMutation({
    mutationFn: async () => {
      await saveEdits()
      return outboundCommunicationsApi.send(email!.id)
    },
    onSuccess: () => { toast.success('Email sent'); onChanged?.(); onClose() },
    onError: (e) => { toast.error(getApiErrorMessage(e, 'Email could not be sent')); refetch(); onChanged?.() },
  })

  const discard = useMutation({
    mutationFn: () => outboundCommunicationsApi.updateStatus(email!.id, 'Cancelled'),
    onSuccess: () => { toast.success('Draft discarded'); onChanged?.(); onClose() },
    onError: (e) => toast.error(getApiErrorMessage(e, 'Could not discard the draft')),
  })

  return (
    <Drawer
      open={!!communicationId}
      onClose={onClose}
      title={editable ? 'Review email' : 'Email'}
      destination={email ? `${email.purpose.replace(/([a-z])([A-Z])/g, '$1 $2')} · ${email.status}` : undefined}
      footer={editable ? (
        <div className="flex justify-between gap-2">
          <button
            type="button"
            className="flex items-center gap-1 px-3 py-2 border rounded-lg text-sm text-slate-600 hover:text-red-600 disabled:opacity-50"
            disabled={discard.isPending || send.isPending || email?.status !== 'Draft'}
            onClick={() => { if (confirm('Discard this draft? It will not be sent.')) discard.mutate() }}
          >
            <XCircle className="h-4 w-4" /> Discard
          </button>
          <button
            type="button"
            className="flex items-center gap-1 px-4 py-2 bg-blue-600 text-white rounded-lg text-sm disabled:opacity-50"
            disabled={send.isPending || !to.trim() || !subject.trim()}
            onClick={() => send.mutate()}
          >
            <Send className="h-4 w-4" /> {send.isPending ? 'Sending…' : 'Send'}
          </button>
        </div>
      ) : undefined}
    >
      {isLoading || !email ? (
        <LoadingSpinner />
      ) : (
        <div className="space-y-3 text-sm">
          {email.failureReason && (
            <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-xs text-red-700">{email.failureReason}</p>
          )}
          <div>
            <label className="text-xs text-slate-500 block mb-1">To</label>
            <input value={to} disabled={email.status !== 'Draft'} onChange={(e) => setTo(e.target.value)} className="w-full border rounded-lg px-3 py-2 text-sm disabled:bg-slate-50" />
          </div>
          <div>
            <label className="text-xs text-slate-500 block mb-1">CC</label>
            <input value={cc} disabled={email.status !== 'Draft'} onChange={(e) => setCc(e.target.value)} className="w-full border rounded-lg px-3 py-2 text-sm disabled:bg-slate-50" />
          </div>
          <div>
            <label className="text-xs text-slate-500 block mb-1">Reply-to</label>
            <p className="text-slate-700">{email.fromName ? `${email.fromName} <${email.fromAddress}>` : email.fromAddress}</p>
          </div>
          <div>
            <label className="text-xs text-slate-500 block mb-1">Subject</label>
            <input value={subject} disabled={email.status !== 'Draft'} onChange={(e) => setSubject(e.target.value)} className="w-full border rounded-lg px-3 py-2 text-sm disabled:bg-slate-50" />
          </div>
          <div>
            <label className="text-xs text-slate-500 block mb-1">Attachments</label>
            {email.attachments.length === 0 ? (
              <p className="text-xs text-slate-400">None</p>
            ) : (
              <ul className="space-y-1">
                {email.attachments.map((a) => (
                  <li key={a.attachmentId} className="flex items-center gap-1 text-slate-700"><Paperclip className="h-3.5 w-3.5 text-slate-400" /> {a.fileName}</li>
                ))}
              </ul>
            )}
          </div>
          <div>
            <label className="text-xs text-slate-500 block mb-1">Message</label>
            <iframe
              title="Email body"
              sandbox=""
              srcDoc={email.bodyHtml}
              className="w-full h-80 rounded-lg border bg-white"
            />
            {editable && <p className="mt-1 text-xs text-slate-400">To change the wording for every email, edit the template in the Doc Library.</p>}
          </div>
        </div>
      )}
    </Drawer>
  )
}
