import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route } from 'react-router-dom'
import { paymentsApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { RECEIPT_LAYOUT_KEY } from '@/lib/devicePrefs'
import { formatDate } from '@/lib/utils'
import { ReceiptPage, receiptPageCss } from './ReceiptPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

function makeReceipt(paymentOverrides: Record<string, unknown> = {}, overrides: Record<string, unknown> = {}) {
  return {
    payment: {
      id: 'pay-1',
      schoolId: 'school-2',
      studentId: 'stu-1',
      studentName: 'Aarav Kumar',
      admissionNo: 101,
      className: 'Class 5',
      receiptNo: 'GVA-00042',
      paymentDate: '2026-07-01',
      amountReceived: 1250.5,
      concessionGiven: 0,
      mode: 'UPI',
      receivedBy: 'staff.meena',
      remarks: 'July dues',
      status: 'Active',
      allocations: [
        { id: 'a1', studentChargeId: 'c1', chargeTypeName: 'Tuition', amountApplied: 1000 },
        { id: 'a2', studentChargeId: 'c2', chargeTypeName: 'Transport', amountApplied: 250.5 },
      ],
      ...paymentOverrides,
    },
    school: { id: 'school-2', name: 'Green Valley Academy', address: 'Boring Road, Patna', location: null, phone: '9876543210', email: null },
    fatherName: 'Raj Kumar',
    items: [
      { studentChargeId: 'c1', chargeTypeName: 'Tuition', description: 'Tuition — 2026-04', dueDate: '2026-04-10', amountApplied: 1000 },
      { studentChargeId: 'c2', chargeTypeName: 'Transport', description: 'Bus route 3', dueDate: '2026-05-10', amountApplied: 250.5 },
    ],
    balanceDue: 3400,
    balanceAsOf: '2026-07-01',
    ...overrides,
  }
}

function renderReceipt(route = '/receipts/pay-1') {
  return renderWithProviders(<ReceiptPage />, {
    route,
    path: '/receipts/:id',
    extraRoutes: <Route path="/collect-fee" element={<p>Collect fee page</p>} />,
  })
}

const receiptDoc = () => screen.getByTestId('receipt-document')

describe('ReceiptPage', () => {
  let printSpy: ReturnType<typeof vi.spyOn>

  beforeEach(() => {
    localStorage.clear()
    // SuperAdmin viewing another school's receipt: the user's own school must not leak onto it.
    authState.current = makeAuth(makeUser('SuperAdmin', { schoolName: 'Rohtas Public School' }))
    vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt() as never)
    printSpy = vi.spyOn(window, 'print').mockImplementation(() => {})
  })

  afterEach(() => {
    printSpy.mockRestore()
    localStorage.clear()
  })

  describe('contents', () => {
    it("shows the payment's own school name, address and phone", async () => {
      renderReceipt()

      expect(await screen.findByText('Green Valley Academy')).toBeInTheDocument()
      expect(screen.getByText('Boring Road, Patna')).toBeInTheDocument()
      expect(screen.getByText('Phone: 9876543210')).toBeInTheDocument()
      expect(screen.queryByText('Rohtas Public School')).not.toBeInTheDocument()
      expect(paymentsApi.receipt).toHaveBeenCalledWith('pay-1')
    })

    it("falls back to the user's own school name only when the receipt has none", async () => {
      authState.current = makeAuth(makeUser('Admin', { schoolId: 'school-2', schoolName: 'Green Valley (from login)' }))
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({}, { school: { id: 'school-2', name: '' } }) as never)
      renderReceipt()

      expect(await screen.findByText('Green Valley (from login)')).toBeInTheDocument()
    })

    it('shows the receipt details with paise preserved', async () => {
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      const doc = within(receiptDoc())

      expect(doc.getByText('GVA-00042')).toBeInTheDocument()
      expect(doc.getByText(formatDate('2026-07-01'))).toBeInTheDocument()
      expect(doc.getByText('Aarav Kumar')).toBeInTheDocument()
      expect(doc.getByText('101')).toBeInTheDocument()
      expect(doc.getByText('Class 5')).toBeInTheDocument()
      expect(doc.getByText('Raj Kumar')).toBeInTheDocument()
      expect(doc.getByText('UPI')).toBeInTheDocument()
      expect(doc.getByText('staff.meena')).toBeInTheDocument()
      expect(doc.getByText('July dues')).toBeInTheDocument()
      expect(doc.getByText('₹1,000')).toBeInTheDocument()
      expect(doc.getByText('₹250.50')).toBeInTheDocument()
      expect(doc.getByTestId('receipt-total')).toHaveTextContent('₹1,250.50')
      expect(screen.getByRole('link', { name: /Back to ledger/ })).toHaveAttribute('href', '/students/stu-1')
    })

    it('says what the payment was allocated to (fee type, month and any extra description)', async () => {
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      const doc = within(receiptDoc())

      expect(doc.getByText('Tuition (Apr 2026)')).toBeInTheDocument()
      expect(doc.getByText('Transport (May 2026)')).toBeInTheDocument()
      expect(doc.getByText('Bus route 3')).toBeInTheDocument()
      // The generated "Tuition — 2026-04" description adds nothing and is not repeated.
      expect(doc.queryByText('Tuition — 2026-04')).not.toBeInTheDocument()
    })

    it('falls back to the allocations when the items are missing', async () => {
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({}, { items: [] }) as never)
      renderReceipt()
      await screen.findByText('Green Valley Academy')

      expect(within(receiptDoc()).getByText('Tuition')).toBeInTheDocument()
      expect(within(receiptDoc()).getByText('Transport')).toBeInTheDocument()
    })

    it('prints the amount in words (Indian numbering, rupees and paise)', async () => {
      renderReceipt()
      expect(await screen.findByTestId('amount-in-words')).toHaveTextContent('Rupees One Thousand Two Hundred Fifty and Fifty Paise Only')
    })

    it('uses lakh and crore for large amounts', async () => {
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({ amountReceived: 1_23_45_678.05 }) as never)
      renderReceipt()
      expect(await screen.findByTestId('amount-in-words')).toHaveTextContent(
        'Rupees One Crore Twenty Three Lakh Forty Five Thousand Six Hundred Seventy Eight and Five Paise Only',
      )
    })

    it('shows the balance still due, with its date', async () => {
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      expect(within(receiptDoc()).getByText(`Balance due as on ${formatDate('2026-07-01')}`)).toBeInTheDocument()
      expect(within(receiptDoc()).getByText('₹3,400')).toBeInTheDocument()
    })

    it('omits the balance when the API has none', async () => {
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({}, { balanceDue: null }) as never)
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      expect(screen.queryByText(/Balance due/)).not.toBeInTheDocument()
    })

    it('lists a concession when one was given', async () => {
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({ concessionGiven: 200 }) as never)
      renderReceipt()

      expect(await screen.findByText('Concession')).toBeInTheDocument()
      expect(screen.getByText('− ₹200')).toBeInTheDocument()
    })
  })

  describe('voided receipts', () => {
    it('marks a voided payment VOID (banner and watermark, both printed)', async () => {
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({ status: 'Voided' }) as never)
      renderReceipt()

      const banners = await screen.findAllByText('VOID — cancelled, not valid')
      expect(banners.length).toBeGreaterThan(0)
      banners.forEach((banner) => expect(banner.closest('.print\\:hidden')).toBeNull())
      expect(within(receiptDoc()).getByText('VOID')).toBeInTheDocument()
    })

    it('marks a voided payment VOID on the thermal layout too', async () => {
      localStorage.setItem(RECEIPT_LAYOUT_KEY, 'thermal80')
      vi.mocked(paymentsApi.receipt).mockResolvedValue(makeReceipt({ status: 'Voided' }) as never)
      renderReceipt()

      expect((await screen.findAllByText('*** VOID — NOT VALID ***')).length).toBeGreaterThan(0)
    })

    it('does not show VOID on an active payment', async () => {
      renderReceipt()

      await screen.findByText('Green Valley Academy')
      expect(screen.queryByText(/VOID/)).not.toBeInTheDocument()
    })
  })

  describe('layouts', () => {
    it('defaults to A5 with an A5 @page rule', async () => {
      const { container } = renderReceipt()
      await screen.findByText('Green Valley Academy')

      expect(receiptDoc()).toHaveAttribute('data-layout', 'a5')
      expect(screen.getByRole('radio', { name: 'A5 sheet' })).toBeChecked()
      expect(container.querySelector('style')?.textContent).toContain('size: A5 portrait')
    })

    it('switching layout re-renders the receipt and is remembered on this device', async () => {
      const { container, unmount } = renderReceipt()
      await screen.findByText('Green Valley Academy')
      const user = userEvent.setup()

      await user.click(screen.getByRole('radio', { name: 'Thermal 80 mm' }))
      expect(receiptDoc()).toHaveAttribute('data-layout', 'thermal80')
      expect(container.querySelector('style')?.textContent).toMatch(/size: 80mm \d+mm; margin: 0/)
      expect(localStorage.getItem(RECEIPT_LAYOUT_KEY)).toBe('thermal80')

      await user.click(screen.getByRole('radio', { name: 'Thermal 58 mm' }))
      expect(localStorage.getItem(RECEIPT_LAYOUT_KEY)).toBe('thermal58')
      unmount()

      // Next receipt on this computer opens in the remembered layout.
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      expect(receiptDoc()).toHaveAttribute('data-layout', 'thermal58')
      expect(screen.getByRole('radio', { name: 'Thermal 58 mm' })).toBeChecked()
    })

    it('ignores an unknown stored layout', async () => {
      localStorage.setItem(RECEIPT_LAYOUT_KEY, 'letter')
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      expect(receiptDoc()).toHaveAttribute('data-layout', 'a5')
    })

    it('sizes thermal pages to the receipt so nothing is cut off', () => {
      expect(receiptPageCss('thermal80', 142)).toContain('@page { size: 80mm 142mm; margin: 0; }')
      expect(receiptPageCss('thermal58', null)).toContain('@page { size: 58mm 297mm; margin: 0; }')
      expect(receiptPageCss('a5', 100)).toContain('@page { size: A5 portrait; margin: 10mm; }')
      // App chrome is hidden in print by its own print:hidden classes; the page padding is removed here.
      expect(receiptPageCss('a5', null)).toContain('main { padding: 0 !important;')
    })
  })

  describe('printing', () => {
    it('"Print Receipt" opens the print dialog', async () => {
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      expect(printSpy).not.toHaveBeenCalled()

      await userEvent.click(screen.getByRole('button', { name: 'Print Receipt' }))
      expect(printSpy).toHaveBeenCalledTimes(1)
    })

    it('?print=1 prints once the receipt has loaded, and only once', async () => {
      renderReceipt('/receipts/pay-1?print=1')

      await screen.findByText('Green Valley Academy')
      await waitFor(() => expect(printSpy).toHaveBeenCalledTimes(1))
      // After printing, Enter goes to the next student.
      expect(screen.getByRole('button', { name: 'Next student' })).toHaveFocus()
      // Changing the layout (a re-render) does not print again.
      await userEvent.click(screen.getByRole('radio', { name: 'Thermal 80 mm' }))
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 120))
      })
      expect(printSpy).toHaveBeenCalledTimes(1)
    })

    it('does not print before the receipt has loaded, or for a missing receipt', async () => {
      vi.mocked(paymentsApi.receipt).mockRejectedValue({ problem: { status: 404 } })
      renderReceipt('/receipts/pay-1?print=1')

      expect(await screen.findByText('Receipt not found')).toBeInTheDocument()
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 120))
      })
      expect(printSpy).not.toHaveBeenCalled()
    })

    it('"Next student" goes back to Collect Fee', async () => {
      renderReceipt()
      await screen.findByText('Green Valley Academy')
      await userEvent.click(screen.getByRole('button', { name: 'Next student' }))
      expect(await screen.findByText('Collect fee page')).toBeInTheDocument()
    })
  })

  describe('not found and errors', () => {
    it('shows "Receipt not found" when the payment does not load', async () => {
      vi.mocked(paymentsApi.receipt).mockRejectedValue({ problem: { status: 404 } })
      renderReceipt()

      expect(await screen.findByText('Receipt not found')).toBeInTheDocument()
    })

    it.each(['Admin', 'Staff'] as const)("%s: another school's receipt (404) shows the not-found state", async (role) => {
      authState.current = makeAuth(makeUser(role))
      vi.mocked(paymentsApi.receipt).mockRejectedValue({ problem: { status: 404, title: 'Not Found' } })
      renderWithProviders(<ReceiptPage />, { route: '/receipts/other-school-pay', path: '/receipts/:id' })

      expect(await screen.findByText('Receipt not found')).toBeInTheDocument()
      expect(paymentsApi.receipt).toHaveBeenCalledWith('other-school-pay')
      expect(screen.queryByText('Green Valley Academy')).not.toBeInTheDocument()
    })

    it('a server error (not a 404) shows a retryable error instead of "not found"', async () => {
      vi.mocked(paymentsApi.receipt).mockRejectedValue({ problem: { status: 500, title: 'Server Error' } })
      renderReceipt()

      expect(await screen.findByText('Receipt unavailable')).toBeInTheDocument()
      expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument()
    })
  })
})
