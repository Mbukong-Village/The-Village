import { useEffect, useId, useRef, useState } from 'react'

import type { ContentAction } from '@village/client/lib/postText'

export type { ContentAction }

interface Props<A extends string> {
  /** "More actions for Sam's post" */
  label: string
  items: { action: A; label: string }[]
  onSelect: (action: A) => void
  /** Class for the ⋯ button (default "icon-button"). */
  buttonClassName?: string
}

// The ⋯ menu on posts and comments. Arrow keys move, Escape closes, focus goes back to the button.
export function ActionsMenu<A extends string = ContentAction>({ label, items, onSelect, buttonClassName = 'icon-button' }: Props<A>) {
  const [open, setOpen] = useState(false)
  const menuId = useId()
  const trigger = useRef<HTMLButtonElement>(null)
  const menu = useRef<HTMLUListElement>(null)

  useEffect(() => {
    if (open) menu.current?.querySelector<HTMLButtonElement>('button')?.focus()
  }, [open])

  function close() {
    setOpen(false)
    trigger.current?.focus()
  }

  function onKeyDown(e: React.KeyboardEvent) {
    const buttons = [...(menu.current?.querySelectorAll<HTMLButtonElement>('button') ?? [])]
    const at = buttons.indexOf(document.activeElement as HTMLButtonElement)
    if (e.key === 'Escape') { e.preventDefault(); close() }
    else if (e.key === 'ArrowDown') { e.preventDefault(); buttons[(at + 1) % buttons.length]?.focus() }
    else if (e.key === 'ArrowUp') { e.preventDefault(); buttons[(at - 1 + buttons.length) % buttons.length]?.focus() }
    else if (e.key === 'Tab') setOpen(false)
  }

  return (
    <div className="post-menu" onBlur={(e) => { if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false) }}>
      <button ref={trigger} type="button" className={buttonClassName} aria-haspopup="menu" aria-expanded={open}
        aria-controls={open ? menuId : undefined} aria-label={label} onClick={() => setOpen((o) => !o)}>
        <span aria-hidden="true">⋯</span>
      </button>
      {open && (
        <ul ref={menu} id={menuId} role="menu" className="menu" onKeyDown={onKeyDown}>
          {items.map((item) => (
            <li key={item.action} role="none">
              <button type="button" role="menuitem" tabIndex={-1}
                className={item.action === 'delete' ? 'menu-danger' : undefined}
                onClick={() => { close(); onSelect(item.action) }}>
                {item.label}
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
