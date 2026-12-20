import type { ReactNode } from 'react'
import { cx } from '@/lib/utils'
import { formatCell, formatDateTimeIST, type ColumnKind, type ReportDocument } from '@/lib/reports'

const NUMERIC: ColumnKind[] = ['money', 'number']

/**
 * Print rules for a report: A4 in the report's orientation, column headers repeated on every page, rows never split across
 * pages, the totals row only once at the end. Everything around the report (sidebar, top bar, filters, buttons) carries
 * print:hidden.
 */
export function reportPrintCss(orientation: ReportDocument['orientation']): string {
  return `@page { size: A4 ${orientation}; margin: 12mm 10mm; }
@media print {
  html, body { background: #fff !important; }
  .min-h-screen { min-height: 0 !important; }
  main { padding: 0 !important; margin: 0 !important; max-width: none !important; }
  .report-doc { font-size: 9pt; color: #000; }
  .report-doc .card { box-shadow: none !important; border: none !important; overflow: visible !important; }
  .report-doc table { width: 100%; border-collapse: collapse; }
  .report-doc thead { display: table-header-group; }
  .report-doc tfoot { display: table-row-group; }
  .report-doc tr { break-inside: avoid; page-break-inside: avoid; }
  .report-doc th, .report-doc td { padding: 3px 5px !important; border-bottom: 1px solid #ccc; }
  .report-doc section { break-inside: auto; }
  .report-doc h3 { break-after: avoid; page-break-after: avoid; }
}`
}

/**
 * A report as tables: letterhead (school, report name, filters, generated-at), then each section with a totals row.
 * The same component is the on-screen view and the print/PDF view.
 */
export function ReportView({ doc, rowAction }: {
  doc: ReportDocument
  /** Extra trailing cell per row of the given section (screen only), e.g. a drill-down link. */
  rowAction?: { section: number; header: string; render: (rowIndex: number) => ReactNode }
}) {
  return (
    <div className="report-doc space-y-5">
      <style>{reportPrintCss(doc.orientation)}</style>
      <header className="border-b border-ledger-line pb-3 text-center">
        <p className="font-display text-xl font-semibold text-ledger-ink">{doc.schoolName}</p>
        <h2 className="mt-0.5 text-base font-semibold text-ledger-ink">{doc.reportName}</h2>
        <p className="text-sm text-ledger-muted">{doc.filterText}</p>
        <p className="text-xs text-ledger-muted">Generated {formatDateTimeIST(doc.generatedAt)}</p>
      </header>
      {doc.sections.map((section, sectionIndex) => {
        const action = rowAction?.section === sectionIndex ? rowAction : undefined
        return (
          <section key={section.title} aria-label={section.title}>
            {doc.sections.length > 1 ? <h3 className="mb-2 font-display text-base font-semibold text-ledger-ink">{section.title}</h3> : null}
            <div className="card overflow-x-auto">
              <table className="w-full table-ledger">
                <thead>
                  <tr>
                    {section.columns.map((column) => (
                      <th key={column.header} scope="col" className={cx(NUMERIC.includes(column.kind) && 'text-right')}>{column.header}</th>
                    ))}
                    {action ? <th className="print:hidden"><span className="sr-only">{action.header}</span></th> : null}
                  </tr>
                </thead>
                <tbody>
                  {section.rows.length === 0 ? (
                    <tr>
                      <td colSpan={section.columns.length + (action ? 1 : 0)} className="py-6 text-center text-sm text-ledger-muted">
                        {section.emptyText ?? 'No data.'}
                      </td>
                    </tr>
                  ) : section.rows.map((row, rowIndex) => {
                    const struck = section.struckRows?.[rowIndex] ?? false
                    return (
                      <tr key={rowIndex} className={cx(struck && 'text-ledger-muted line-through')} data-struck={struck || undefined}>
                        {section.columns.map((column, c) => (
                          <td key={column.header} className={cx(NUMERIC.includes(column.kind) && 'text-right font-mono')}>
                            {formatCell(row[c] ?? null, column.kind)}
                          </td>
                        ))}
                        {action ? <td className="text-right print:hidden">{action.render(rowIndex)}</td> : null}
                      </tr>
                    )
                  })}
                </tbody>
                {section.totals && section.rows.length > 0 ? (
                  <tfoot>
                    <tr className="border-t-2 border-ledger-ink font-semibold text-ledger-ink">
                      {section.columns.map((column, c) => (
                        <td key={column.header} className={cx('py-2', NUMERIC.includes(column.kind) && 'text-right font-mono')}>
                          {c === 0 ? String(section.totals![0] ?? '') : section.totals![c] == null ? '' : formatCell(section.totals![c], column.kind)}
                        </td>
                      ))}
                      {action ? <td className="print:hidden" /> : null}
                    </tr>
                  </tfoot>
                ) : null}
              </table>
            </div>
          </section>
        )
      })}
    </div>
  )
}
