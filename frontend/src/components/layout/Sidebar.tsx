import { NavLink } from 'react-router-dom'
import { useAuth } from '@/context/AuthContext'
import { cx } from '@/lib/utils'
import type { Role } from '@/types'

interface SidebarProps {
  isOpen: boolean
  onClose: () => void
}

interface NavItem {
  to: string
  label: string
  roles: Role[]
}

const navItems: NavItem[] = [
  { to: '/', label: 'Dashboard', roles: ['SuperAdmin', 'Admin', 'Staff'] },
  { to: '/students', label: 'Students', roles: ['SuperAdmin', 'Admin', 'Staff'] },
  { to: '/transport-fees', label: 'Transport Fees', roles: ['SuperAdmin', 'Admin'] },
  { to: '/fee-structures', label: 'Fee Structures', roles: ['SuperAdmin', 'Admin'] },
  { to: '/collect-fee', label: 'Collect Fee', roles: ['SuperAdmin', 'Admin', 'Staff'] },
  { to: '/defaulters', label: 'Defaulters', roles: ['SuperAdmin', 'Admin', 'Staff'] },
  { to: '/concessions', label: 'Concessions', roles: ['SuperAdmin', 'Admin'] },
  { to: '/reports', label: 'Reports', roles: ['SuperAdmin', 'Admin', 'Staff'] },
  // Same screen: SuperAdmin configures every school, an Admin only sees and edits their own.
  { to: '/schools', label: 'School Config', roles: ['SuperAdmin'] },
  { to: '/schools', label: 'My School', roles: ['Admin'] },
  { to: '/extra-charges', label: 'Extra Charges', roles: ['SuperAdmin', 'Admin'] },
  { to: '/charge-rules', label: 'Charge Rules', roles: ['SuperAdmin', 'Admin'] },
  { to: '/audit-log', label: 'Audit Log', roles: ['SuperAdmin', 'Admin'] },
  { to: '/users', label: 'Users', roles: ['SuperAdmin', 'Admin'] },
  { to: '/academic-year', label: 'Start New Year', roles: ['SuperAdmin', 'Admin'] },
]

export function Sidebar({ isOpen, onClose }: SidebarProps) {
  const { user } = useAuth()
  const brandName = user?.role === 'SuperAdmin' ? 'SCHOOL CORE' : user?.schoolName?.trim() || 'SCHOOL CORE'
  const academicYear = user?.currentAcademicYear?.trim()

  return (
    <aside className={cx(
      'fixed inset-y-0 left-0 z-40 flex w-72 flex-col bg-ledger-ink text-ledger-paper shadow-2xl transition-transform duration-200 md:sticky md:top-0 md:h-screen md:w-60 md:translate-x-0 md:shadow-none print:hidden',
      isOpen ? 'translate-x-0' : '-translate-x-full',
    )}>
      <div className="px-6 py-6 border-b border-white/10">
        <p className="font-display text-lg font-semibold tracking-tight">{brandName}</p>
        <p className="text-xs text-ledger-paper/60 mt-0.5">Fee Management</p>
      </div>
      <nav className="flex-1 px-3 py-4 space-y-1 overflow-y-auto">
        {navItems
          .filter((item) => !user || item.roles.includes(user.role))
          .map((item) => (
            <NavLink
              key={`${item.to}:${item.label}`}
              to={item.to}
              end={item.to === '/'}
              onClick={onClose}
              className={({ isActive }) =>
                cx(
                  'block rounded-md px-3 py-2 text-sm font-medium transition',
                  isActive ? 'bg-ledger-gold text-ledger-ink' : 'text-ledger-paper/80 hover:bg-white/10 hover:text-ledger-paper',
                )
              }
            >
              {item.label}
            </NavLink>
          ))}
      </nav>
      {academicYear ? (
        <div className="px-6 py-4 border-t border-white/10 text-xs text-ledger-paper/50">
          Academic Year {academicYear}
        </div>
      ) : null}
    </aside>
  )
}
