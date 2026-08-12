import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import { studentsApi, schoolsApi } from '@/api'
import ValidationSummary from '@/components/common/ValidationSummary'

export function ImportStudentsPage() {
  const { user } = useAuth()
  const navigate = useNavigate()
  const [file, setFile] = useState<File | null>(null)
  const [schoolId, setSchoolId] = useState(user?.schoolId ?? '')
  const [previewRows, setPreviewRows] = useState<any[] | null>(null)
  const [mapping, setMapping] = useState({ admissionNo: 'AdmissionNo', name: 'Name', classId: 'ClassId', className: 'ClassName', status: 'Status' })
  const { data: schools } = useQuery({ queryKey: ['schools'], queryFn: schoolsApi.list })

  const queryClient = useQueryClient()
  const [successMessage, setSuccessMessage] = useState<string | null>(null)

  const mutation = useMutation({
    mutationFn: () => {
      if (!file) throw new Error('File required')
      return studentsApi.import(file, user?.role === 'SuperAdmin' ? (schoolId || undefined) : undefined)
    },
    onSuccess: () => {
      queryClient.invalidateQueries({ queryKey: ['students'] })
      setSuccessMessage('Import completed successfully.')
    },
  })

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
        {user?.role === 'SuperAdmin' && (
          <div>
            <label className="field-label">School</label>
            <select className="field-input" value={schoolId} onChange={(e) => setSchoolId(e.target.value)}>
              <option value="">Select school</option>
              {schools?.map((s: any) => (
                <option key={s.id} value={s.id}>{s.name}</option>
              ))}
            </select>
          </div>
        )}

        <div>
          <label className="field-label">Excel file (.xlsx/.xls)</label>
          <input type="file" accept=".xlsx,.xls" onChange={(e) => { const f = e.target.files?.[0] ?? null; setFile(f); setPreviewRows(null); if (f) parseFileForPreview(f) }} />
        </div>

        {previewRows && (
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

        {mutation.isError && <ValidationSummary errors={[(mutation.error as any)?.message || 'Import failed']} />}

        {successMessage && (
          <div className="p-3 rounded bg-emerald-100 border border-emerald-200 text-emerald-900">
            {successMessage}
          </div>
        )}

        {mutation.data && (
          <div className="p-3 rounded bg-ledger-muted/10">
            <p className="font-medium">Import result</p>
            <p>Imported: {(mutation.data as any).importedCount ?? (mutation.data.ImportedCount ?? 0)}</p>
            <p>Failed: {(mutation.data as any).failedCount ?? (mutation.data.FailedCount ?? 0)}</p>
            <details className="mt-2">
              <summary className="text-sm">Errors</summary>
              <pre className="text-xs mt-2">{JSON.stringify((mutation.data as any).errors ?? (mutation.data.Errors ?? []), null, 2)}</pre>
            </details>
          </div>
        )}

        <div className="flex gap-3">
          <button className="btn-primary" onClick={() => mutation.mutate()} disabled={!file || mutation.isPending}>
            {mutation.isPending ? 'Importing…' : 'Import'}
          </button>
          <button className="btn-secondary" onClick={() => { setFile(null); setSchoolId(user?.schoolId ?? '') }}>Reset</button>
        </div>
      </div>
    </div>
  )
}
