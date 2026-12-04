import { useEffect, useRef } from 'react'
import { createPortal } from 'react-dom'
import { X } from 'lucide-react'

interface DrawerProps {
  open: boolean
  onClose: () => void
  /** What the drawer is doing, e.g. "Add LOB". */
  title: string
  /** Where it is being done, e.g. "Program X › Carrier Y". Shown under the title. */
  destination?: React.ReactNode
  children: React.ReactNode
  /** Action buttons, pinned to the bottom of the drawer. */
  footer?: React.ReactNode
}

/**
 * Right-anchored drawer for add/edit forms (UI guide §19 Entity drawer: --drawer-w,
 * full height, dimmed backdrop, dismiss on Esc / click-outside / close icon).
 * Built on the native <dialog> like TaskDetailDrawer, so focus trapping and Esc come for free.
 * Portaled to <body> so parent layout utilities (e.g. space-y-*) can't shift its margins.
 */
export function Drawer({ open, onClose, title, destination, children, footer }: DrawerProps) {
  if (!open) return null
  return (
    <DrawerDialog onClose={onClose} title={title} destination={destination} footer={footer}>
      {children}
    </DrawerDialog>
  )
}

function DrawerDialog({ onClose, title, destination, children, footer }: Omit<DrawerProps, 'open'>) {
  const dialogRef = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const dialog = dialogRef.current
    if (!dialog) return
    dialog.showModal()
    return () => { if (dialog.open) dialog.close() }
  }, [])

  return createPortal(
    <dialog
      ref={dialogRef}
      onCancel={(e) => { e.preventDefault(); onClose() }}
      onClick={(e) => { if (e.target === e.currentTarget) onClose() }}
      className="sims-drawer flex flex-col p-0"
      aria-label={title}
    >
      <div className="sims-modal-head shrink-0 items-start">
        <div className="min-w-0">
          <h2 className="sims-modal-title">{title}</h2>
          {destination && (
            <div className="mt-0.5 truncate" style={{ fontSize: 11.5, color: 'var(--ink-3)' }}>
              {destination}
            </div>
          )}
        </div>
        <button type="button" onClick={onClose} className="sims-icon-btn" aria-label="Close">
          <X size={16} strokeWidth={1.7} />
        </button>
      </div>
      <div className="flex-1 space-y-3 overflow-y-auto px-4 py-4">{children}</div>
      {footer && <div className="sims-modal-foot shrink-0">{footer}</div>}
    </dialog>,
    document.body,
  )
}
