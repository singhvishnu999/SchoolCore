import { describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { Sidebar } from './Sidebar'

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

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
    expect(links()).toEqual(['Dashboard', 'Students', 'Collect Fee', 'Defaulters'])
  })

  it('does not offer Collect Fee to Accountant', () => {
    authState.current = makeAuth(makeUser('Accountant'))
    renderSidebar()
    expect(links()).toEqual(['Dashboard', 'Students', 'Defaulters'])
  })

  it('shows Admin everything except School Config', () => {
    authState.current = makeAuth(makeUser('Admin'))
    renderSidebar()
    expect(links()).toContain('Users')
    expect(links()).toContain('Fee Structures')
    expect(links()).not.toContain('School Config')
  })

  it('shows SuperAdmin School Config', () => {
    authState.current = makeAuth(makeUser('SuperAdmin'))
    renderSidebar()
    expect(links()).toContain('School Config')
  })
})
