import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import { paymentsApi, schoolsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { ReceiptPage } from './ReceiptPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const schools = [
  { id: 'school-1', name: 'Rohtas Public School', address: 'Moresarai, Sasaram, Rohtas', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active' },
  { id: 'school-2', name: 'Green Valley Academy', address: 'Boring Road, Patna', academicYearStartMonth: 4, currentAcademicYear: '2026-27', status: 'Active' },
]

function makePayment(overrides: Record<string, unknown> = {}) {
  return {
    id: 'pay-1',
    schoolId: 'school-2',
    studentId: 'stu-1',
    studentName: 'Aarav Kumar',
    admissionNo: 101,
    className: 'Class 5',
    receiptNo: 'GVA-2026-0042',
    paymentDate: '2026-07-01T10:00:00',
    amountReceived: 1250.5,
    concessionGiven: 0,
    mode: 'UPI',
    receivedBy: 'staff.meena',
    status: 'Active',
    allocations: [
      { id: 'a1', studentChargeId: 'c1', chargeTypeName: 'Tuition', amountApplied: 1000 },
      { id: 'a2', studentChargeId: 'c2', chargeTypeName: 'Transport', amountApplied: 250.5 },
    ],
    ...overrides,
  }
}

function renderReceipt() {
  return renderWithProviders(<ReceiptPage />, { route: '/receipts/pay-1', path: '/receipts/:id' })
}

describe('ReceiptPage', () => {
  beforeEach(() => {
    // SuperAdmin viewing another school's receipt: the user's own school must not leak onto it.
    authState.current = makeAuth(makeUser('SuperAdmin', { schoolName: 'Rohtas Public School' }))
    vi.mocked(schoolsApi.list).mockResolvedValue(schools)
    vi.mocked(paymentsApi.get).mockResolvedValue(makePayment())
  })

  it("shows the payment's own school name and address, not a hard-coded one", async () => {
    renderReceipt()

    expect(await screen.findByText('Green Valley Academy')).toBeInTheDocument()
    expect(screen.getByText('Boring Road, Patna')).toBeInTheDocument()
    expect(screen.queryByText('Rohtas Public School')).not.toBeInTheDocument()
    expect(screen.queryByText('Moresarai, Sasaram, Rohtas')).not.toBeInTheDocument()
    expect(paymentsApi.get).toHaveBeenCalledWith('pay-1')
  })

  it("falls back to the signed-in user's school name when the school list is unavailable", async () => {
    authState.current = makeAuth(makeUser('Admin', { schoolName: 'Green Valley Academy' }))
    vi.mocked(schoolsApi.list).mockRejectedValue({ problem: { status: 403 } })
    renderReceipt()

    expect(await screen.findByText('Receipt No. GVA-2026-0042')).toBeInTheDocument()
    expect(screen.getByText('Green Valley Academy')).toBeInTheDocument()
  })

  it('shows receipt details with paise preserved', async () => {
    renderReceipt()

    expect(await screen.findByText('Receipt No. GVA-2026-0042')).toBeInTheDocument()
    expect(screen.getByText('Aarav Kumar')).toBeInTheDocument()
    expect(screen.getByText('₹1,000')).toBeInTheDocument()
    expect(screen.getByText('₹250.50')).toBeInTheDocument()
    expect(screen.getByText('₹1,250.50')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Back to ledger/ })).toHaveAttribute('href', '/students/stu-1')
  })

  it('lists a concession when one was given', async () => {
    vi.mocked(paymentsApi.get).mockResolvedValue(makePayment({ concessionGiven: 200 }))
    renderReceipt()

    expect(await screen.findByText('Concession')).toBeInTheDocument()
    expect(screen.getByText('− ₹200')).toBeInTheDocument()
  })

  it('marks a voided payment as VOIDED', async () => {
    vi.mocked(paymentsApi.get).mockResolvedValue(makePayment({ status: 'Voided' }))
    renderReceipt()

    expect(await screen.findByText('Voided — not valid')).toBeInTheDocument()
  })

  it('does not show the VOIDED marker on an active payment', async () => {
    renderReceipt()

    await screen.findByText('Receipt No. GVA-2026-0042')
    expect(screen.queryByText(/Voided/i)).not.toBeInTheDocument()
  })

  it('shows "Receipt not found" when the payment does not load', async () => {
    vi.mocked(paymentsApi.get).mockRejectedValue({ problem: { status: 404 } })
    renderReceipt()

    expect(await screen.findByText('Receipt not found')).toBeInTheDocument()
  })
})
