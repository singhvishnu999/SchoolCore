import { useRef, useState } from 'react'
import { transportFeesApi } from '@/api'
import { getErrorMessage } from '@/lib/errors'
import type { TransportFee } from '@/types'
import { StepActions, StepError, StepHeader } from './fields'

interface Row {
  key: string
  /** Set once saved: later saves update the area (PUT) instead of creating another. */
  id?: string
  area: string
  fee: string
  notes: string
  saved?: { area: string; fee: number; notes: string }
  error?: string
}

function parseFee(text: string): number | null {
  const value = Number(text.trim())
  return text.trim() && Number.isFinite(value) ? Math.round(value * 100) / 100 : null
}

/** Step 4 (optional): transport areas and their monthly fees. */
export function TransportStep({
  schoolId,
  transportFees,
  onBack,
  onSkip,
  onSaved,
}: {
  schoolId: string
  transportFees: TransportFee[]
  onBack: () => void
  onSkip: () => void
  onSaved: () => Promise<void> | void
}) {
  const nextKey = useRef(0)
  const newRow = (): Row => ({ key: `new-${nextKey.current++}`, area: '', fee: '', notes: '' })
  const [rows, setRows] = useState<Row[]>(() => {
    const saved = transportFees.map((t) => ({
      key: t.id,
      id: t.id,
      area: t.area,
      fee: String(t.monthlyFee),
      notes: t.notes ?? '',
      saved: { area: t.area, fee: t.monthlyFee, notes: t.notes ?? '' },
    }))
    return saved.length ? saved : [newRow()]
  })
  const [generalError, setGeneralError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  const update = (key: string, patch: Partial<Row>) => setRows((current) => current.map((row) => (row.key === key ? { ...row, ...patch } : row)))

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    setGeneralError(null)
    const candidates = rows.filter((row) => row.id || row.area.trim() || row.fee.trim())
    if (!candidates.length) {
      // Nothing entered: the same as skipping.
      onSkip()
      return
    }

    const counts = new Map<string, number>()
    for (const row of candidates) counts.set(row.area.trim(), (counts.get(row.area.trim()) ?? 0) + 1)
    const checked = candidates.map((row) => {
      const area = row.area.trim()
      const fee = parseFee(row.fee)
      let error: string | undefined
      if (area.length < 2) error = 'Area name must be at least 2 characters.'
      else if ((counts.get(area) ?? 0) > 1) error = 'Two rows have this area.'
      else if (fee === null || fee < 0) error = 'Monthly fee must be 0 or more.'
      return { ...row, error }
    })
    if (checked.some((row) => row.error)) {
      setRows(checked)
      return
    }

    setSaving(true)
    const result: Row[] = []
    for (const row of checked) {
      const input = { area: row.area.trim(), monthlyFee: parseFee(row.fee)!, notes: row.notes.trim() || undefined }
      const unchanged = row.saved && row.saved.area === input.area && row.saved.fee === input.monthlyFee && row.saved.notes === (input.notes ?? '')
      if (unchanged) {
        result.push(row)
        continue
      }
      try {
        const saved: TransportFee = row.id ? await transportFeesApi.update(row.id, input) : await transportFeesApi.create({ ...input, schoolId })
        result.push({ ...row, id: saved?.id ?? row.id, saved: { area: input.area, fee: input.monthlyFee, notes: input.notes ?? '' }, error: undefined })
      } catch (err) {
        result.push({ ...row, error: getErrorMessage(err, 'The transport fee could not be saved.') })
      }
    }
    setRows(result)
    setSaving(false)

    if (result.some((row) => row.error)) {
      setGeneralError('Some areas were not saved. Fix the marked rows and save again.')
      return
    }
    await onSaved()
  }

  return (
    <form className="space-y-5" onSubmit={onSubmit} noValidate>
      <StepHeader title="Transport (optional)">
        Areas served by the school transport and their monthly fee. Skip this step if the school has no transport; you can add
        areas later on the Transport Fees page. Saved areas can be edited but not removed.
      </StepHeader>
      <StepError message={generalError} />

      <table className="w-full table-ledger">
        <thead>
          <tr>
            <th>Area</th>
            <th className="w-44">Monthly fee (₹)</th>
            <th>Notes</th>
            <th className="w-24"></th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row, index) => (
            <tr key={row.key}>
              <td>
                <input className="field-input" aria-label={`Area ${index + 1}`} aria-invalid={!!row.error} value={row.area} onChange={(e) => update(row.key, { area: e.target.value, error: undefined })} />
                {row.error ? <p className="mt-1 text-xs text-ledger-rust">{row.error}</p> : null}
                {row.id ? <span className="mt-1 block text-xs text-ledger-muted">Saved</span> : null}
              </td>
              <td>
                <input type="number" min={0} step="0.01" className="field-input" aria-label={`Monthly fee ${index + 1}`} value={row.fee} onChange={(e) => update(row.key, { fee: e.target.value, error: undefined })} />
              </td>
              <td>
                <input className="field-input" aria-label={`Notes ${index + 1}`} value={row.notes} onChange={(e) => update(row.key, { notes: e.target.value })} />
              </td>
              <td className="text-right">
                {row.id ? null : (
                  <button type="button" className="text-sm font-semibold text-ledger-rust hover:underline" onClick={() => setRows((current) => current.filter((r) => r.key !== row.key))}>
                    Remove
                  </button>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <button type="button" className="btn-secondary" onClick={() => setRows((current) => [...current, newRow()])}>
        Add area
      </button>

      <StepActions onBack={onBack} onSkip={onSkip} saving={saving} />
    </form>
  )
}
