import { useEffect, useState } from 'react'
import { Outlet, useLocation } from 'react-router-dom'
import { Sidebar } from './Sidebar'
import { Topbar } from './Topbar'

const titleByPath: Record<string, string> = {
  '/': 'Executive Dashboard',
  '/students': 'Student Directory',
  '/students/import': 'Import Students',
  '/transport-fees': 'Transport Fees',
  '/fee-structures': 'Fee Structures',
  '/collect-fee': 'Collect Fee',
  '/defaulters': 'Defaulter Dashboard',
  '/concessions': 'Concession Report',
  '/reports': 'Reports',
  '/charge-rules': 'Charge Rules',
  '/audit-log': 'Audit Log',
  '/users': 'User Management',
  '/academic-year': 'Start New Academic Year',
  '/schools': 'Schools',
}

function resolveTitle(pathname: string): string {
  if (titleByPath[pathname]) return titleByPath[pathname]
  if (pathname.startsWith('/students/')) return 'Student Ledger'
  if (pathname.startsWith('/receipts/')) return 'Receipt'
  if (pathname === '/schools/new' || /^\/schools\/[^/]+\/setup$/.test(pathname)) return 'School Setup'
  return 'Rohtas ERP'
}

export function AppShell() {
  const location = useLocation()
  const [sidebarOpen, setSidebarOpen] = useState(false)

  useEffect(() => {
    setSidebarOpen(false)
  }, [location.pathname])

  return (
    <div className="flex min-h-screen bg-ledger-paper">
      {sidebarOpen ? (
        <button
          type="button"
          aria-label="Close navigation"
          className="fixed inset-0 z-30 bg-ledger-ink/60 backdrop-blur-sm md:hidden"
          onClick={() => setSidebarOpen(false)}
        />
      ) : null}
      <Sidebar isOpen={sidebarOpen} onClose={() => setSidebarOpen(false)} />
      <div className="flex-1 flex flex-col min-w-0">
        <Topbar title={resolveTitle(location.pathname)} onToggleSidebar={() => setSidebarOpen((value) => !value)} />
        <main className="flex-1 px-4 py-6 sm:px-6 max-w-7xl w-full mx-auto">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
