import React from 'react'

export function ValidationSummary({ errors }: { errors: string[] | Record<string, string[]> | null }) {
  if (!errors) return null

  let items: string[] = []
  if (Array.isArray(errors)) items = errors
  else if (typeof errors === 'object') {
    Object.values(errors).forEach((v) => { if (Array.isArray(v)) items.push(...v.map(String)) })
  }

  if (!items.length) return null

  return (
    <div role="alert" aria-live="assertive" className="mb-3 rounded bg-ledger-rust/10 px-3 py-2 text-ledger-rust text-sm">
      {items.map((m, i) => (
        <div key={i}>{m}</div>
      ))}
    </div>
  )
}

export default ValidationSummary
