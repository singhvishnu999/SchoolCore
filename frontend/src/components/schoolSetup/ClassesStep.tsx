import { useRef, useState } from 'react'
import { studentsApi } from '@/api'
import { useConfirm } from '@/components/common/ConfirmDialog'
import { getErrorMessage } from '@/lib/errors'
import { CLASS_PRESET, nextSortOrder } from '@/lib/schoolSetup'
import type { ClassRoom } from '@/types'
import { StepActions, StepError, StepHeader } from './fields'

interface Row {
  key: string
  /** Set once the class is saved: later saves update it instead of creating another. */
  id?: string
  name: string
  sortOrder: number
  saved?: { name: string; sortOrder: number }
  error?: string
}

function rowsFrom(classes: ClassRoom[]): Row[] {
  return [...classes]
    .sort((a, b) => a.sortOrder - b.sortOrder || a.name.localeCompare(b.name))
    .map((c) => ({ key: c.id, id: c.id, name: c.name, sortOrder: c.sortOrder, saved: { name: c.name, sortOrder: c.sortOrder } }))
}

/**
 * Step 2: several classes at once. Saved classes are listed for editing (PUT), new rows are created (POST), so going
 * back to this step never duplicates a class.
 */
export function ClassesStep({
  schoolId,
  classes,
  onBack,
  onSaved,
}: {
  schoolId: string
  classes: ClassRoom[]
  onBack: () => void
  onSaved: () => Promise<void> | void
}) {
  const [rows, setRows] = useState<Row[]>(() => rowsFrom(classes))
  const [generalError, setGeneralError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)
  const nextKey = useRef(0)
  const confirm = useConfirm()

  const newKey = () => `new-${nextKey.current++}`
  const update = (key: string, patch: Partial<Row>) => setRows((current) => current.map((row) => (row.key === key ? { ...row, ...patch } : row)))

  const addRow = () => setRows((current) => [...current, { key: newKey(), name: '', sortOrder: nextSortOrder(current) }])

  const quickFill = () => {
    setGeneralError(null)
    setRows((current) => {
      const existing = new Set(current.map((row) => row.name.trim().toLowerCase()))
      // Blank new rows are replaced by the preset.
      const kept = current.filter((row) => row.id || row.name.trim())
      let sortOrder = nextSortOrder(kept)
      const added = CLASS_PRESET.filter((name) => !existing.has(name.toLowerCase())).map((name) => ({ key: newKey(), name, sortOrder: sortOrder++ }))
      return [...kept, ...added]
    })
  }

  const removeRow = async (row: Row) => {
    if (!row.id) {
      setRows((current) => current.filter((r) => r.key !== row.key))
      return
    }
    const ok = await confirm(`Delete the saved class "${row.saved?.name ?? row.name}"? This cannot be undone.`)
    if (!ok) return
    try {
      await studentsApi.deleteClass(row.id)
      setRows((current) => current.filter((r) => r.key !== row.key))
    } catch (err) {
      update(row.key, { error: getErrorMessage(err, 'The class could not be deleted. It may be in use by students or fees.') })
    }
  }

  const validate = (candidates: Row[]): Row[] => {
    const seen = new Map<string, number>()
    for (const row of candidates) seen.set(row.name.trim().toLowerCase(), (seen.get(row.name.trim().toLowerCase()) ?? 0) + 1)
    return candidates.map((row) => {
      const name = row.name.trim()
      let error: string | undefined
      if (name.length < 2) error = 'Class name must be at least 2 characters.'
      else if (name.length > 100) error = 'Class name is too long.'
      else if ((seen.get(name.toLowerCase()) ?? 0) > 1) error = 'Two classes have this name.'
      else if (!Number.isInteger(row.sortOrder) || row.sortOrder < 1) error = 'Sort order must be 1 or more.'
      return { ...row, error }
    })
  }

  const onSubmit = async (event: React.FormEvent) => {
    event.preventDefault()
    setGeneralError(null)
    // Blank new rows are ignored; saved classes must keep a name.
    const candidates = validate(rows.filter((row) => row.id || row.name.trim()))
    if (!candidates.length) {
      setGeneralError('Add at least one class (or use the quick fill).')
      return
    }
    if (candidates.some((row) => row.error)) {
      setRows(candidates)
      return
    }

    setSaving(true)
    const result: Row[] = []
    for (const row of candidates) {
      const input = { name: row.name.trim(), sortOrder: row.sortOrder }
      const changed = !row.saved || row.saved.name !== input.name || row.saved.sortOrder !== input.sortOrder
      if (!changed) {
        result.push({ ...row, error: undefined })
        continue
      }
      try {
        const saved: ClassRoom = row.id ? await studentsApi.updateClass(row.id, input) : await studentsApi.createClass({ ...input, schoolId })
        const id = saved?.id ?? row.id
        result.push({ ...row, ...input, id, saved: input, error: undefined })
      } catch (err) {
        result.push({ ...row, error: getErrorMessage(err, 'The class could not be saved.') })
      }
    }
    setRows(result)
    setSaving(false)

    if (result.some((row) => row.error)) {
      setGeneralError('Some classes were not saved. Fix the marked rows and save again; saved classes are not created twice.')
      return
    }
    await onSaved()
  }

  return (
    <form className="space-y-5" onSubmit={onSubmit} noValidate>
      <StepHeader title="Classes">Add every class the school teaches. You can edit the list before saving.</StepHeader>
      <StepError message={generalError} />

      <div className="flex flex-wrap gap-3">
        <button type="button" className="btn-secondary" onClick={quickFill}>
          Quick fill: Nursery, LKG, UKG, Class 1–12
        </button>
        <button type="button" className="btn-secondary" onClick={addRow}>
          Add class
        </button>
      </div>

      {rows.length ? (
        <table className="w-full table-ledger">
          <thead>
            <tr>
              <th>Class name</th>
              <th className="w-32">Sort order</th>
              <th className="w-24"></th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row, index) => (
              <tr key={row.key}>
                <td>
                  <input
                    className="field-input"
                    aria-label={`Class name ${index + 1}`}
                    aria-invalid={!!row.error}
                    value={row.name}
                    onChange={(e) => update(row.key, { name: e.target.value, error: undefined })}
                  />
                  {row.error ? <p className="mt-1 text-xs text-ledger-rust">{row.error}</p> : null}
                  {row.id ? <span className="mt-1 block text-xs text-ledger-muted">Saved</span> : null}
                </td>
                <td>
                  <input
                    type="number"
                    min={1}
                    className="field-input"
                    aria-label={`Sort order ${index + 1}`}
                    value={Number.isNaN(row.sortOrder) ? '' : row.sortOrder}
                    onChange={(e) => update(row.key, { sortOrder: e.target.valueAsNumber, error: undefined })}
                  />
                </td>
                <td className="text-right">
                  <button type="button" className="text-sm font-semibold text-ledger-rust hover:underline" onClick={() => removeRow(row)} aria-label={`Remove ${row.name || `row ${index + 1}`}`}>
                    Remove
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <p className="text-sm text-ledger-muted">No classes yet. Use the quick fill or add them one by one.</p>
      )}

      <StepActions onBack={onBack} saving={saving} />
    </form>
  )
}
