import { useRef, type KeyboardEvent, type ReactNode } from 'react'
import { cx } from '@/lib/utils'

export interface TabItem<T extends string> {
  id: T
  label: ReactNode
}

/** DOM ids shared by a tab and its panel (aria-controls / aria-labelledby). */
export function tabIds(idPrefix: string, tab: string) {
  return { tab: `${idPrefix}-tab-${tab}`, panel: `${idPrefix}-panel-${tab}` }
}

/**
 * WAI-ARIA tabs (automatic activation): Tab moves into the tab list onto the selected tab, Left/Right arrows move between
 * tabs (wrapping), Home/End jump to the first/last tab. Only the selected tab is in the Tab order.
 * Render the matching panel with <TabPanel> using the same idPrefix.
 */
export function Tabs<T extends string>({ idPrefix, tabs, selected, onSelect, label }: {
  idPrefix: string
  tabs: TabItem<T>[]
  selected: T
  onSelect: (tab: T) => void
  label: string
}) {
  const refs = useRef(new Map<T, HTMLButtonElement | null>())

  const focusTab = (index: number) => {
    const tab = tabs[(index + tabs.length) % tabs.length]
    onSelect(tab.id)
    refs.current.get(tab.id)?.focus()
  }

  const onKeyDown = (event: KeyboardEvent<HTMLButtonElement>, index: number) => {
    const moves: Record<string, () => void> = {
      ArrowRight: () => focusTab(index + 1),
      ArrowLeft: () => focusTab(index - 1),
      Home: () => focusTab(0),
      End: () => focusTab(tabs.length - 1),
    }
    const move = moves[event.key]
    if (!move) return
    event.preventDefault()
    move()
  }

  return (
    <div role="tablist" aria-label={label} className="flex gap-1 overflow-x-auto border-b border-ledger-line">
      {tabs.map((tab, index) => {
        const active = tab.id === selected
        const ids = tabIds(idPrefix, tab.id)
        return (
          <button
            key={tab.id}
            ref={(element) => { refs.current.set(tab.id, element) }}
            type="button"
            role="tab"
            id={ids.tab}
            aria-selected={active}
            aria-controls={ids.panel}
            tabIndex={active ? 0 : -1}
            onClick={() => onSelect(tab.id)}
            onKeyDown={(event) => onKeyDown(event, index)}
            className={cx(
              '-mb-px whitespace-nowrap border-b-2 px-4 py-2 text-sm font-semibold transition-colors focus:outline-none focus-visible:ring-2 focus-visible:ring-ledger-gold',
              active ? 'border-ledger-gold text-ledger-ink' : 'border-transparent text-ledger-muted hover:text-ledger-ink',
            )}
          >
            {tab.label}
          </button>
        )
      })}
    </div>
  )
}

export function TabPanel({ idPrefix, tab, children, className }: { idPrefix: string; tab: string; children: ReactNode; className?: string }) {
  const ids = tabIds(idPrefix, tab)
  return (
    <div role="tabpanel" id={ids.panel} aria-labelledby={ids.tab} tabIndex={0} className={cx('focus:outline-none', className)}>
      {children}
    </div>
  )
}
