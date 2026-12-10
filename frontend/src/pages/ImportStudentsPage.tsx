import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import { studentsApi, schoolsApi } from '@/api'
import ValidationSummary from '@/components/common/ValidationSummary'
import { getErrorMessage } from '@/lib/errors'
import { isSuperAdmin, schoolIdForRequest, useTenantKey } from '@/lib/tenant'
import type { StudentImportResult } from '@/types'

function ImportErrors({ errors }: { errors: string[] }) {
  if (!errors.length) return null
  return (
    <div className="mt-2">
      <p className="text-sm font-medium text-ledger-rust">Errors ({errors.length})</p>
      <ul className="mt-1 max-h-64 list-disc overflow-y-auto pl-5 text-sm text-ledger-rust" aria-label="Import errors">
        {errors.map((message, i) => <li key={i}>{message}</li>)}
      </ul>
    </div>
  )
}

export function ImportStudentsPage() {
  const { user } = useAuth()
  const navigate = useNavigate()
  const [file, setFile] = useState<File | null>(null)
  // Only a SuperAdmin picks the target school; everyone else imports into their own school.
  const superAdmin = isSuperAdmin(user)
  const [schoolId, setSchoolId] = useState('')
  const [previewRows, setPreviewRows] = useState<any[] | null>(null)
  // Bumped by Reset to remount the file input: clearing only the state would leave the old file name showing, and
  // choosing that same file again would then fire no change event.
  const [fileInputKey, setFileInputKey] = useState(0)
  const tenantKey = useTenantKey()
  const { data: schools } = useQuery({ queryKey: ['schools', tenantKey], queryFn: schoolsApi.list, enabled: superAdmin })

  const queryClient = useQueryClient()
  // Step 1: dry run (validates the file, saves nothing). Step 2: the real, all-or-nothing import.
  const [dryRun, setDryRun] = useState<StudentImportResult | null>(null)
  const [result, setResult] = useState<StudentImportResult | null>(null)
  const targetSchoolId = schoolIdForRequest(user, schoolId)

  const dryRunMutation = useMutation({
    mutationFn: () => {
      if (!file) throw new Error('Choose a file first.')
      return studentsApi.import(file, targetSchoolId, { dryRun: true })
    },
    onMutate: () => {
      setDryRun(null)
      setResult(null)
      importMutation.reset()
    },
    onSuccess: (data) => setDryRun(data),
  })

  const importMutation = useMutation({
    mutationFn: () => {
      if (!file) throw new Error('Choose a file first.')
      return studentsApi.import(file, targetSchoolId)
    },
    onMutate: () => setResult(null),
    onSuccess: (data) => {
      setResult(data)
      setDryRun(null)
      if (data.importedCount > 0) {
        queryClient.invalidateQueries({ queryKey: ['students'] })
        queryClient.invalidateQueries({ queryKey: ['dashboard'] })
      }
    },
  })

  const resetFlow = () => {
    setDryRun(null)
    setResult(null)
    dryRunMutation.reset()
    importMutation.reset()
  }

  const canConfirm = !!dryRun && dryRun.failedCount === 0 && dryRun.importedCount > 0 && dryRun.errors.length === 0
  const busy = dryRunMutation.isPending || importMutation.isPending
  const requestError = dryRunMutation.error ?? importMutation.error

  const parseFileForPreview = async (f: File) => {
    try {
      const XLSX = await import('xlsx')
      const arrayBuffer = await f.arrayBuffer()
      const workbook = XLSX.read(arrayBuffer, { type: 'array' })
      const sheet = workbook.Sheets[workbook.SheetNames[0]]
      const json = XLSX.utils.sheet_to_json(sheet, { defval: '' })
      setPreviewRows((json as any[]).slice(0, 50))
    } catch (e) {
      setPreviewRows(null)
    }
  }

  return (
    <div className="space-y-4">
      <div className="flex items-center justify-between">
        <h2 className="text-lg font-semibold">Import Students</h2>
        <button className="btn-ghost" onClick={() => navigate('/students')}>Back</button>
      </div>

      <div className="card p-5 space-y-4">
        {superAdmin && (
          <div>
            <label className="field-label">School</label>
            <select aria-label="School" className="field-input" value={schoolId} onChange={(e) => { setSchoolId(e.target.value); resetFlow() }}>
              <option value="">Select school</option>
              {schools?.map((s: any) => (
                <option key={s.id} value={s.id}>{s.name}</option>
              ))}
            </select>
          </div>
        )}

        <div>
          <label htmlFor="import-file" className="field-label">Excel file (.xlsx/.xls)</label>
          <input key={fileInputKey} id="import-file" type="file" accept=".xlsx,.xls" onChange={(e) => { const f = e.target.files?.[0] ?? null; setFile(f); setPreviewRows(null); resetFlow(); if (f) parseFileForPreview(f) }} />
        </div>

        {/* An empty sheet (or headers only) has no rows: nothing to preview, and previewRows[0] would be undefined. */}
        {previewRows && previewRows.length > 0 && (
          <div className="p-3 rounded bg-white/80 border">
            <p className="font-medium mb-2">Preview (first {previewRows.length} rows)</p>
            <div className="overflow-x-auto">
              <table className="w-full table-ledger text-sm">
                <thead>
                  <tr>
                    {Object.keys(previewRows[0]).slice(0, 10).map((k) => (<th key={k}>{k}</th>))}
                  </tr>
                </thead>
                <tbody>
                  {previewRows.map((r, i) => (
                    <tr key={i}>
                      {Object.keys(previewRows[0]).slice(0, 10).map((k) => (<td key={k}>{String((r as any)[k] ?? '')}</td>))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}

        {requestError && <ValidationSummary errors={[getErrorMessage(requestError, 'Import failed.')]} />}

        {dryRun && (
          <div className="p-3 rounded border border-ledger-line bg-white" data-testid="dry-run-result">
            <p className="font-medium">Check result — nothing has been saved yet</p>
            <p>Ready to import: {dryRun.importedCount}</p>
            <p>Rows with errors: {dryRun.failedCount}</p>
            {canConfirm ? (
              <p className="mt-2 text-sm text-ledger-moss">All rows are valid. Click "Confirm import" to save {dryRun.importedCount} student{dryRun.importedCount === 1 ? '' : 's'}.</p>
            ) : (
              <p className="mt-2 text-sm text-ledger-rust">
                {dryRun.failedCount > 0 || dryRun.errors.length > 0
                  ? 'Fix the errors below in the file and check it again. The import is all-or-nothing, so no rows will be saved while any row fails.'
                  : 'The file contains no students to import.'}
              </p>
            )}
            <ImportErrors errors={dryRun.errors} />
          </div>
        )}

        {result && (
          result.importedCount > 0 && result.failedCount === 0 ? (
            <div role="status" className="p-3 rounded bg-emerald-100 border border-emerald-200 text-emerald-900">
              Imported {result.importedCount} student{result.importedCount === 1 ? '' : 's'} successfully.
            </div>
          ) : (
            <div role="alert" className="p-3 rounded bg-ledger-rust/10 border border-ledger-rust/30 text-ledger-rust">
              <p className="font-medium">
                {result.importedCount > 0
                  ? `Imported ${result.importedCount} student${result.importedCount === 1 ? '' : 's'}, but ${result.failedCount} row${result.failedCount === 1 ? '' : 's'} failed.`
                  : 'No students were imported.'}
              </p>
              {result.failedCount > 0 && <p className="text-sm">Rows with errors: {result.failedCount}</p>}
              <ImportErrors errors={result.errors} />
            </div>
          )
        )}

        <div className="flex flex-wrap gap-3">
          <button className="btn-primary" onClick={() => dryRunMutation.mutate()} disabled={!file || busy || (superAdmin && !schoolId)}>
            {dryRunMutation.isPending ? 'Checking…' : 'Check file'}
          </button>
          <button className="btn-gold" onClick={() => importMutation.mutate()} disabled={!canConfirm || busy}>
            {importMutation.isPending ? 'Importing…' : 'Confirm import'}
          </button>
          <button className="btn-secondary" onClick={() => { setFile(null); setPreviewRows(null); setSchoolId(''); setFileInputKey((k) => k + 1); resetFlow() }}>Reset</button>
        </div>
      </div>
    </div>
  )
}
