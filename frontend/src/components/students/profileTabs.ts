import type { AuthUser } from '@/types'

type TabUser = Pick<AuthUser, 'role'> | null | undefined

export const PROFILE_TABS = ['overview', 'fees', 'payments', 'history'] as const
export type ProfileTab = (typeof PROFILE_TABS)[number]

export const PROFILE_TAB_LABELS: Record<ProfileTab, string> = {
  overview: 'Overview',
  fees: 'Fees & Ledger',
  payments: 'Payments',
  history: 'History',
}

/** The audit log (and so a student's History tab) is Admin/SuperAdmin only; the API answers 403 to Staff. */
export function canSeeStudentHistory(user: TabUser): boolean {
  return user?.role === 'Admin' || user?.role === 'SuperAdmin'
}

/** Every signed-in role may edit a student of its own school (PUT /students/{id} is open to Staff too). */
export function canEditStudent(user: TabUser): boolean {
  return !!user
}

export function visibleProfileTabs(user: TabUser): ProfileTab[] {
  return PROFILE_TABS.filter((tab) => tab !== 'history' || canSeeStudentHistory(user))
}

/** The `?tab=` value if the user may see that tab, else Overview (unknown or forbidden values never break the page). */
export function profileTabFrom(value: string | null, user: TabUser): ProfileTab {
  return visibleProfileTabs(user).find((tab) => tab === value) ?? 'overview'
}
