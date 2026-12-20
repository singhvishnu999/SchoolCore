import { describe, expect, it, vi } from 'vitest'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClientProvider } from '@tanstack/react-query'
import { MemoryRouter } from 'react-router-dom'
import { AuthProvider, useAuth as useRealAuth } from '@/context/AuthContext'
import { auth } from '@/api'
import { createTestQueryClient } from '@/test/utils'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { Sidebar } from './Sidebar'

vi.mock('@/api')

// Most tests drive useAuth() directly; `authState.real` switches to the real provider for the refresh test.
const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth, real: false }))
vi.mock('@/context/AuthContext', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/context/AuthContext')>()
  return { ...actual, useAuth: () => (authState.real ? actual.useAuth() : authState.current) }
})

function renderSidebar() {
  return renderWithProviders(<Sidebar isOpen onClose={() => {}} />)
}

function brand() {
  // The brand name is the first paragraph in the sidebar header.
  return screen.getByText('Fee Management').previousElementSibling
}

describe('Sidebar school name', () => {
  it("shows the user's school name", () => {
    authState.current = makeAuth(makeUser('Admin', { schoolName: 'Green Valley Academy' }))
    renderSidebar()
    expect(brand()).toHaveTextContent('Green Valley Academy')
  })

  it.each([
    ['empty', ''],
    ['blank', '   '],
    ['missing', undefined],
  ])('falls back to "SCHOOL CORE" when the school name is %s', (_label, schoolName) => {
    authState.current = makeAuth(makeUser('Staff', { schoolName }))
    renderSidebar()
    expect(brand()).toHaveTextContent(/^SCHOOL CORE$/)
  })

  it('trims surrounding whitespace from the school name', () => {
    authState.current = makeAuth(makeUser('Admin', { schoolName: '  Green Valley Academy  ' }))
    renderSidebar()
    expect(brand()?.textContent).toBe('Green Valley Academy')
  })

  it('always shows "SCHOOL CORE" for SuperAdmin', () => {
    authState.current = makeAuth(makeUser('SuperAdmin', { schoolName: 'Green Valley Academy' }))
    renderSidebar()
    expect(brand()).toHaveTextContent(/^SCHOOL CORE$/)
  })
})

describe('Sidebar navigation', () => {
  const links = () => screen.getAllByRole('link').map((link) => link.textContent)

  it('hides admin-only screens from Staff', () => {
    authState.current = makeAuth(makeUser('Staff'))
    renderSidebar()
    expect(links()).toEqual(['Dashboard', 'Students', 'Collect Fee', 'Defaulters', 'Reports'])
  })


  it('shows Admin "My School" (their own school) instead of School Config', () => {
    authState.current = makeAuth(makeUser('Admin'))
    renderSidebar()
    expect(links()).toContain('Users')
    expect(links()).toContain('Fee Structures')
    expect(links()).not.toContain('School Config')
    expect(links()).toContain('My School')
    expect(screen.getByRole('link', { name: 'My School' })).toHaveAttribute('href', '/schools')
  })

  it('shows SuperAdmin School Config (and no "My School")', () => {
    authState.current = makeAuth(makeUser('SuperAdmin'))
    renderSidebar()
    expect(links()).toContain('School Config')
    expect(links()).not.toContain('My School')
    expect(screen.getByRole('link', { name: 'School Config' })).toHaveAttribute('href', '/schools')
  })

  it('never shows Staff a schools link', () => {
    authState.current = makeAuth(makeUser('Staff'))
    renderSidebar()
    expect(links()).not.toContain('School Config')
    expect(links()).not.toContain('My School')
  })
})

describe('Sidebar academic year', () => {
  it("shows the user's current academic year", () => {
    authState.current = makeAuth(makeUser('Admin', { currentAcademicYear: '2027-28' }))
    renderSidebar()
    expect(screen.getByText('Academic Year 2027-28')).toBeInTheDocument()
  })

  it.each([
    ['null', null],
    ['missing', undefined],
    ['blank', '  '],
  ])('hides the academic-year line when it is %s', (_label, currentAcademicYear) => {
    authState.current = makeAuth(makeUser('SuperAdmin', { currentAcademicYear }))
    renderSidebar()
    expect(screen.queryByText(/Academic Year/)).not.toBeInTheDocument()
  })

  it('never shows the old hard-coded year', () => {
    authState.current = makeAuth(makeUser('Admin', { currentAcademicYear: '2030-31' }))
    renderSidebar()
    expect(screen.queryByText(/2026–27/)).not.toBeInTheDocument()
  })
})

describe('Sidebar with the real AuthProvider', () => {
  function RefreshButton() {
    const { refreshUser } = useRealAuth()
    return <button onClick={() => void refreshUser()}>refresh</button>
  }

  it('updates the school name and academic year after refreshUser()', async () => {
    authState.real = true
    try {
      vi.mocked(auth.getCurrentUser).mockResolvedValueOnce({
        user: { id: 'u1', username: 'admin', role: 'Admin', schoolId: 's1', schoolName: 'Old Name School', currentAcademicYear: '2026-27' },
      })
      render(
        <QueryClientProvider client={createTestQueryClient()}>
          <AuthProvider>
            <MemoryRouter>
              <Sidebar isOpen onClose={() => {}} />
              <RefreshButton />
            </MemoryRouter>
          </AuthProvider>
        </QueryClientProvider>,
      )
      expect(await screen.findByText('Old Name School')).toBeInTheDocument()
      expect(screen.getByText('Academic Year 2026-27')).toBeInTheDocument()

      vi.mocked(auth.getCurrentUser).mockResolvedValueOnce({
        user: { id: 'u1', username: 'admin', role: 'Admin', schoolId: 's1', schoolName: 'New Name School', currentAcademicYear: '2027-28' },
      })
      await userEvent.setup().click(screen.getByRole('button', { name: 'refresh' }))

      expect(await screen.findByText('New Name School')).toBeInTheDocument()
      expect(screen.getByText('Academic Year 2027-28')).toBeInTheDocument()
      expect(auth.getCurrentUser).toHaveBeenCalledTimes(2)
    } finally {
      authState.real = false
    }
  })
})
