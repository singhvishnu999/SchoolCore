import { useState } from 'react'
import { feeStructuresApi } from '@/api'
import { getErrorMessage } from '@/lib/errors'
import type { ClassRoom, FeeStructure } from '@/types'
import { StepActions, StepError, StepHeader } from './fields'

interface Row {
  classId: string
  className: string
  /** Set once the class has a fee structure: later saves update it (PUT) instead of creating another. */
  feeId?: string
  amount: string
  savedAmount?: number
  notes?: string
  error?: string
}

function parseAmount(text: string): number | null {
  const value = Number(text.trim())
  return text.trim() && Number.isFinite(value) ? Math.round(value * 100) / 100 : null
}

/**
 * Step 3: monthly tuition per class (the fee-structure model has one amount per class). Admission fees are charged per
 * student when they are admitted, so they are not part of this step.
 */
export function FeesStep({
  schoolId,
  classes,
  feeStructures,
  onBack,
  onSaved,
}: {
  schoolId: string
  classes: ClassRoom[]
  feeStructures: FeeStructure[]
  onBack: () => void
  onSaved: () => Promise<void> | void
}) {
  const [rows, setRows] = useState<Row[]>(() =>
    [...classes]
      .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
      .map((c) => {
        const fee = feeStructures.find((f) => f.classId === c.id)
        return { classId: c.id, className: c.name, feeId: fee?.id, amount: fee ? String(fee.monthlyTuitionFee) : '', savedAmount: fee?.monthlyTuitionFee, notes: fee?.notes ?? undefined }
      }),
  )
  const [copyAmount, setCopyAmount] = useState('')
  const [generalError, setGeneralError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  const update = (classId: string, patch: Partial<Row>) => setRows((current) => current.map((row) => (row.classId === classId ? { ...row, ...patch } : row)))

  const copyToAll = () => {
    const amount = parseAmount(copyAmount)
    if (amount === null || amount <= 0) {
      setGeneralError('Enter an amount greater than zero to copy to every class.')
      return
    }
    setGeneralError(null)
    setRows((current) => current.map((row) => ({ ...row, amount: String(amount), error: undefined })))
  }

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    setGeneralError(null)
    const checked = rows.map((row) => {
      if (!row.amount.trim()) return { ...row, error: row.feeId ? 'A saved fee cannot be cleared here; enter an amount.' : undefined }
      const amount = parseAmount(row.amount)
      return { ...row, error: amount === null || amount <= 0 ? 'Monthly tuition must be greater than zero.' : undefined }
    })
    if (checked.some((row) => row.error)) {
      setRows(checked)
      return
    }

    setSaving(true)
    const result: Row[] = []
    for (const row of checked) {
      const amount = parseAmount(row.amount)
      if (amount === null || (row.feeId && row.savedAmount === amount)) {
        result.push(row)
        continue
      }
      const input = { classId: row.classId, className: row.className, monthlyTuitionFee: amount, notes: row.notes || undefined }
      try {
        const saved: FeeStructure = row.feeId ? await feeStructuresApi.update(row.feeId, input) : await feeStructuresApi.create({ ...input, schoolId })
        result.push({ ...row, feeId: saved?.id ?? row.feeId, savedAmount: amount, error: undefined })
      } catch (err) {
        result.push({ ...row, error: getErrorMessage(err, 'The fee could not be saved.') })
      }
    }
    setRows(result)
    setSaving(false)

    if (result.some((row) => row.error)) {
      setGeneralError('Some fees were not saved. Fix the marked rows and save again.')
      return
    }
    await onSaved()
  }

  const missing = rows.filter((row) => !row.amount.trim()).length

  return (
    <form className="space-y-5" onSubmit={onSubmit} noValidate>
      <StepHeader title="Fee structure">
        Monthly tuition for each class; students are charged it every month of the academic year. Admission fees are entered per
        student when they are admitted.
      </StepHeader>
      <StepError message={generalError} />

      {rows.length ? (
        <>
          <div className="flex flex-wrap items-end gap-3">
            <div>
              <label htmlFor="setup-copy-amount" className="field-label">Same monthly tuition for every class</label>
              <input id="setup-copy-amount" type="number" min={0} step="0.01" className="field-input" value={copyAmount} onChange={(e) => setCopyAmount(e.target.value)} />
            </div>
            <button type="button" className="btn-secondary" onClick={copyToAll}>
              Copy to all classes
            </button>
          </div>

          <table className="w-full table-ledger">
            <thead>
              <tr>
                <th>Class</th>
                <th className="w-56">Monthly tuition (₹)</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.classId}>
                  <td>
                    {row.className}
                    {row.feeId ? <span className="block text-xs text-ledger-muted">Saved</span> : null}
                  </td>
                  <td>
                    <input
                      type="number"
                      min={0}
                      step="0.01"
                      className="field-input"
                      aria-label={`Monthly tuition for ${row.className}`}
                      aria-invalid={!!row.error}
                      value={row.amount}
                      onChange={(e) => update(row.classId, { amount: e.target.value, error: undefined })}
                    />
                    {row.error ? <p className="mt-1 text-xs text-ledger-rust">{row.error}</p> : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {missing ? <p className="text-sm text-ledger-muted">{missing} {missing === 1 ? 'class has' : 'classes have'} no fee yet; you can add it later on the Fee Structures page.</p> : null}
        </>
      ) : (
        <p className="text-sm text-ledger-muted">This school has no classes yet. Go back and add them first.</p>
      )}

      <StepActions onBack={onBack} saving={saving} />
    </form>
  )
}
