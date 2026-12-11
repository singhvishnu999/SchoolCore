import { Link } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { feeStructuresApi, studentsApi } from '@/api'
import { useAuth } from '@/context/AuthContext'
import { setupStatusFor } from '@/lib/schoolSetup'
import { useTenantKey } from '@/lib/tenant'
import type { ClassRoom, FeeStructure } from '@/types'

/**
 * Dashboard card for an Admin whose own school is not ready for students yet (no classes, or classes without a monthly
 * tuition). Hidden for every other role and once both are done.
 */
export function SetupChecklist() {
  const { user } = useAuth()
  const tenantKey = useTenantKey()
  const isAdmin = user?.role === 'Admin' && !!user.schoolId
  const { data: classes } = useQuery({ queryKey: ['classes', tenantKey], queryFn: studentsApi.classes, enabled: isAdmin })
  const { data: feeStructures } = useQuery({ queryKey: ['fee-structures', tenantKey], queryFn: feeStructuresApi.list, enabled: isAdmin })

  if (!isAdmin || !Array.isArray(classes) || !Array.isArray(feeStructures)) return null
  const status = setupStatusFor(user.schoolId!, { classes: classes as ClassRoom[], feeStructures: feeStructures as FeeStructure[] })
  if (status.classes && status.fees) return null

  const items = [
    { done: status.classes, label: 'Add your classes', to: '/schools', link: 'My School' },
    {
      done: status.fees,
      label: status.classes && status.classesWithoutFees.length
        ? `Set the monthly tuition (${status.classesWithoutFees.length} ${status.classesWithoutFees.length === 1 ? 'class has' : 'classes have'} none)`
        : 'Set the monthly tuition of each class',
      to: '/fee-structures',
      link: 'Fee Structures',
    },
    { done: false, optional: true, label: 'Transport areas and fees, if the school runs transport', to: '/transport-fees', link: 'Transport Fees' },
  ]

  return (
    <section aria-label="School setup checklist" className="card p-5">
      <p className="font-display text-base font-semibold text-ledger-ink">Finish setting up your school</p>
      <p className="mt-1 text-sm text-ledger-muted">Students are charged from these settings, so set them before adding or importing students.</p>
      <ul className="mt-3 space-y-2 text-sm">
        {items.map((item) => (
          <li key={item.to} className="flex flex-wrap items-center gap-2">
            <span className={item.done ? 'text-ledger-moss' : item.optional ? 'text-ledger-muted' : 'text-ledger-rust'}>
              {item.done ? 'Done' : item.optional ? 'Optional' : 'To do'}
            </span>
            <span className={item.done ? 'text-ledger-muted line-through' : 'text-ledger-ink'}>{item.label}</span>
            {item.done ? null : (
              <Link to={item.to} className="font-semibold text-ledger-goldDark hover:underline">
                {item.link}
              </Link>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
