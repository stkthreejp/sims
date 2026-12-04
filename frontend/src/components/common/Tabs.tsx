import { useId, useRef, type KeyboardEvent, type ReactNode } from 'react'

export interface TabItem<T extends string> {
  id: T
  label: ReactNode
  /** Optional count shown after the label (mono, muted), per UI guide §17 underline tabs. */
  count?: number
}

interface TabsProps<T extends string> {
  tabs: TabItem<T>[]
  active: T
  onChange: (id: T) => void
  /** Accessible name for the tab strip. */
  label: string
  className?: string
}

/**
 * Page-level underline tabs (SIMS UI Guide §17). Renders the tab strip only;
 * pair each panel with `tabPanelProps(id)` so screen readers link tab and panel.
 */
export function Tabs<T extends string>({ tabs, active, onChange, label, className }: TabsProps<T>) {
  const baseId = useId()
  const refs = useRef<Array<HTMLButtonElement | null>>([])

  const onKeyDown = (e: KeyboardEvent<HTMLDivElement>) => {
    const index = tabs.findIndex((t) => t.id === active)
    let next = -1
    if (e.key === 'ArrowRight') next = (index + 1) % tabs.length
    else if (e.key === 'ArrowLeft') next = (index - 1 + tabs.length) % tabs.length
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = tabs.length - 1
    if (next < 0) return
    e.preventDefault()
    onChange(tabs[next].id)
    refs.current[next]?.focus()
  }

  return (
    <div role="tablist" aria-label={label} className={`sd-tabs${className ? ` ${className}` : ''}`} onKeyDown={onKeyDown}>
      {tabs.map((tab, i) => {
        const selected = tab.id === active
        return (
          <button
            key={tab.id}
            ref={(el) => { refs.current[i] = el }}
            type="button"
            role="tab"
            id={tabId(baseId, tab.id)}
            aria-selected={selected}
            aria-controls={panelId(tab.id)}
            tabIndex={selected ? 0 : -1}
            className={`sd-tab${selected ? ' active' : ''}`}
            onClick={() => onChange(tab.id)}
          >
            {tab.label}
            {tab.count !== undefined && <span className="cnt">{tab.count}</span>}
          </button>
        )
      })}
    </div>
  )
}

function tabId(baseId: string, id: string) {
  return `${baseId}-tab-${id}`
}

function panelId(id: string) {
  return `tabpanel-${id}`
}

/** Props for the panel element that belongs to tab `id`. */
export function tabPanelProps(id: string) {
  return { role: 'tabpanel' as const, id: panelId(id) }
}
