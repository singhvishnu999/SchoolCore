import { cx } from '@/lib/utils'

type StampTone = 'paid' | 'pending' | 'partial' | 'voided' | 'neutral'

const toneStyles: Record<StampTone, string> = {
  paid: 'bg-ledger-moss/10 text-ledger-moss ring-1 ring-ledger-moss/30',
  pending: 'bg-ledger-rust/10 text-ledger-rust ring-1 ring-ledger-rust/30',
  partial: 'bg-ledger-gold/15 text-ledger-goldDark ring-1 ring-ledger-gold/40',
  voided: 'bg-ledger-muted/10 text-ledger-muted ring-1 ring-ledger-muted/30 line-through',
  neutral: 'bg-ledger-ink/5 text-ledger-ink ring-1 ring-ledger-ink/20',
}

export function StampBadge({ tone, children }: { tone: StampTone; children: React.ReactNode }) {
  return <span className={cx('stamp-badge', toneStyles[tone])}>{children}</span>
}
