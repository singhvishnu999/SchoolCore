import React, { createContext, useContext, useState } from 'react'

const ConfirmContext = createContext<(message: string) => Promise<boolean>>(() => Promise.resolve(false))

export function ConfirmProvider({ children }: { children: React.ReactNode }) {
  const [open, setOpen] = useState(false)
  const [message, setMessage] = useState('')
  const [resolver, setResolver] = useState<(value: boolean) => void>(() => () => {})

  const confirm = (msg: string) => {
    setMessage(msg)
    setOpen(true)
    return new Promise<boolean>((resolve) => {
      setResolver(() => resolve)
    })
  }

  const handleClose = (result: boolean) => {
    setOpen(false)
    resolver(result)
  }

  return (
    <ConfirmContext.Provider value={confirm}>
      {children}
      {open && (
        <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40">
          <div className="bg-white rounded-lg p-6 w-full max-w-md border border-ledger-line">
            <div className="text-lg font-semibold text-ledger-ink">Confirm</div>
            <div className="mt-3 text-sm text-ledger-ink">{message}</div>
            <div className="mt-4 flex justify-end gap-3">
              <button onClick={() => handleClose(false)} className="btn-secondary">Cancel</button>
              <button onClick={() => handleClose(true)} className="btn-gold">Confirm</button>
            </div>
          </div>
        </div>
      )}
    </ConfirmContext.Provider>
  )
}

export function useConfirm() {
  return useContext(ConfirmContext)
}
