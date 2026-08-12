import { cx } from '@/lib/utils'

export function StatCard({
  label,
  value,
  sublabel,
  accent = 'ink',
}: {
  label: string
  value: string
  sublabel?: string
  accent?: 'ink' | 'gold' | 'moss' | 'rust'
}) {
  const accentColor = {
    ink: 'text-ledger-ink',
    gold: 'text-ledger-goldDark',
    moss: 'text-ledger-moss',
    rust: 'text-ledger-rust',
  }[accent]

  return (
    <div className="card p-5">
      <p className="text-xs font-semibold uppercase tracking-wide text-ledger-muted">{label}</p>
      <p className={cx('mt-2 font-display text-3xl font-semibold', accentColor)}>{value}</p>
      {sublabel && <p className="mt-1 text-xs text-ledger-muted">{sublabel}</p>}
    </div>
  )
}
