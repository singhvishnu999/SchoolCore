import { beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route, useParams } from 'react-router-dom'
import { paymentsApi, studentsApi } from '@/api'
import { deferred, makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { Role } from '@/types'
import { CollectFeePage } from './CollectFeePage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const STUDENT_ID = 'stu-1'
const PAST = '2020-04-10'
const FUTURE = '2099-04-10'

const student = {
  id: STUDENT_ID,
  schoolId: 'school-1',
  name: 'Aarav Kumar',
  admissionNo: 101,
  className: 'Class 5',
  fatherName: 'Raj Kumar',
  motherName: 'Sita Devi',
}

function charge(id: string, chargeTypeName: string, amount: number, dueDate: string, status: 'Active' | 'Voided' = 'Active') {
  return { id, schoolId: 'school-1', studentId: STUDENT_ID, chargeTypeId: `t-${chargeTypeName}`, chargeTypeName, amount, dueDate, academicYear: '2026-27', status }
}

function payment(id: string, status: 'Active' | 'Voided', allocations: [string, number][]) {
  return {
    id,
    status,
    amountReceived: allocations.reduce((sum, [, amt]) => sum + amt, 0),
    allocations: allocations.map(([studentChargeId, amountApplied], i) => ({ id: `${id}-a${i}`, studentChargeId, chargeTypeName: 'Tuition', amountApplied })),
  }
}

/**
 * Remaining per charge:
 *  c-tuition-apr  1000 - 400 (active payment)          = 600  due now
 *  c-transport    500  - 0   (its payment was voided)  = 500  due now
 *  c-exam         300 voided charge                    = excluded
 *  c-tuition-next 1000, due in the future              = 1000 upcoming
 * => due now 1100, upcoming 1000, total outstanding 2100
 */
const ledger = {
  charges: [
    charge('c-tuition-apr', 'Tuition', 1000, PAST),
    charge('c-transport', 'Transport', 500, '2020-05-10T00:00:00'),
    charge('c-exam', 'Exam Fee', 300, PAST, 'Voided'),
    charge('c-tuition-next', 'Tuition', 1000, FUTURE),
  ],
  payments: [
    payment('p-active', 'Active', [['c-tuition-apr', 400]]),
    payment('p-voided', 'Voided', [['c-transport', 500]]),
  ],
}

function ReceiptStub() {
  const { id } = useParams()
  return <p>Receipt {id}</p>
}

function renderPage(role: Role) {
  authState.current = makeAuth(makeUser(role, { username: `${role.toLowerCase()}.cashier` }))
  const view = renderWithProviders(<CollectFeePage />, {
    route: { pathname: '/collect-fee', state: { studentId: STUDENT_ID } },
    path: '/collect-fee',
    extraRoutes: <Route path="/receipts/:id" element={<ReceiptStub />} />,
  })
  const input = (name: string) => view.container.querySelector<HTMLInputElement>(`input[name="${name}"]`)
  const form = view.container.querySelector('form')!
  return { ...view, input, form }
}

async function renderLoaded(role: Role) {
  const view = renderPage(role)
  // Wait for the ledger-derived breakdown, not just the student header.
  await screen.findByText('Total outstanding')
  return view
}

function rowValue(label: string) {
  const labelEl = screen.getByText(label, { selector: 'span' })
  return within(labelEl.parentElement as HTMLElement).getAllByText(/₹/).at(-1)?.textContent
}

const submitButton = () => screen.getByRole('button', { name: /Collect Fee & Generate Receipt|Recording…/ })

describe('CollectFeePage', () => {
  beforeEach(() => {
    vi.mocked(studentsApi.get).mockResolvedValue(student)
    vi.mocked(studentsApi.feeStatus).mockResolvedValue({ studentId: STUDENT_ID, academicYear: '2026-27', totalDue: 1500, totalPaid: 400, balance: 1100 })
    vi.mocked(studentsApi.ledger).mockResolvedValue(ledger)
    vi.mocked(studentsApi.list).mockResolvedValue([])
    vi.mocked(paymentsApi.create).mockResolvedValue({ id: 'pay-1' })
  })

  describe('outstanding amounts', () => {
    it('splits "Due now" from upcoming charges and ignores voided payments and voided charges', async () => {
      await renderLoaded('Staff')

      expect(screen.getByText('Aarav Kumar')).toBeInTheDocument()
      expect(rowValue('Due now')).toBe('₹1,100')
      expect(rowValue('Upcoming (not yet due)')).toBe('₹1,000')
      expect(rowValue('Total outstanding')).toBe('₹2,100')
      expect(screen.getByText('Total outstanding (incl. upcoming): ₹2,100')).toBeInTheDocument()
    })

    it('breaks the due-now amount down by fee type (only charges due to date)', async () => {
      await renderLoaded('Staff')

      // Tuition: only the past-due April charge (600 left); the future one is upcoming.
      expect(rowValue('Tuition')).toBe('₹600')
      // Transport: the voided payment no longer settles it.
      expect(rowValue('Transport')).toBe('₹500')
      // The voided Exam Fee charge is not owed at all.
      expect(screen.queryByText('Exam Fee')).not.toBeInTheDocument()
    })

    it('shows the server fee-status balance as the headline "Due Now"', async () => {
      await renderLoaded('Staff')
      const headline = screen.getByText('Due Now').nextElementSibling
      expect(headline).toHaveTextContent('₹1,100')
    })

    it('hides the "incl. upcoming" note when nothing is upcoming', async () => {
      vi.mocked(studentsApi.ledger).mockResolvedValue({ ...ledger, charges: ledger.charges.filter((c) => c.dueDate !== FUTURE) })
      await renderLoaded('Staff')

      expect(rowValue('Total outstanding')).toBe('₹1,100')
      expect(screen.queryByText(/Total outstanding \(incl\. upcoming\)/)).not.toBeInTheDocument()
    })

    it('says so when nothing is outstanding', async () => {
      vi.mocked(studentsApi.ledger).mockResolvedValue({ charges: [charge('c1', 'Tuition', 500, PAST)], payments: [payment('p1', 'Active', [['c1', 500]])] })
      renderPage('Staff')
      expect(await screen.findByText('No outstanding charges found for this student.')).toBeInTheDocument()
    })

    it('tells the cashier when part of the amount is an advance', async () => {
      const { input } = await renderLoaded('Staff')
      await userEvent.type(input('amountReceived')!, '{selectall}1500')
      expect(screen.getByText('₹400 will be applied in advance to upcoming charges.')).toBeInTheDocument()
    })
  })

  describe('submitting a payment', () => {
    it('posts the payment and opens the receipt', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}1100')
      await user.selectOptions(screen.getByRole('combobox'), 'UPI')
      await user.type(input('remarks')!, 'April dues')
      await user.click(submitButton())

      expect(await screen.findByText('Receipt pay-1')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)
      expect(paymentsApi.create).toHaveBeenCalledWith({
        studentId: STUDENT_ID,
        amountReceived: 1100,
        concessionGiven: 0,
        mode: 'UPI',
        remarks: 'April dues',
        receivedBy: 'staff.cashier',
      })
    })

    it('a double click only records the payment once', async () => {
      const pending = deferred<{ id: string }>()
      vi.mocked(paymentsApi.create).mockReturnValue(pending.promise)
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}500')
      await user.dblClick(submitButton())

      await waitFor(() => expect(submitButton()).toHaveTextContent('Recording…'))
      expect(submitButton()).toBeDisabled()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)

      await act(async () => pending.resolve({ id: 'pay-1' }))
      expect(await screen.findByText('Receipt pay-1')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)
    })

    it('two back-to-back submits (e.g. Enter + click) only record the payment once', async () => {
      const pending = deferred<{ id: string }>()
      vi.mocked(paymentsApi.create).mockReturnValue(pending.promise)
      const { input, form } = await renderLoaded('Staff')

      fireEvent.change(input('amountReceived')!, { target: { value: '500' } })
      // Bypasses the disabled button entirely: only the synchronous in-flight guard can stop the second post.
      fireEvent.submit(form)
      fireEvent.submit(form)
      fireEvent.submit(form)

      await waitFor(() => expect(paymentsApi.create).toHaveBeenCalled())
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 20))
      })
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)

      await act(async () => pending.resolve({ id: 'pay-1' }))
      expect(await screen.findByText('Receipt pay-1')).toBeInTheDocument()
    })

    it('allows retrying after a failed request', async () => {
      vi.mocked(paymentsApi.create)
        .mockRejectedValueOnce({ problem: { title: 'Payment service unavailable' } })
        .mockResolvedValueOnce({ id: 'pay-2' })
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}500')
      await user.click(submitButton())
      expect(await screen.findByRole('alert')).toHaveTextContent('Payment service unavailable')

      await user.click(submitButton())
      expect(await screen.findByText('Receipt pay-2')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledTimes(2)
    })

    it('shows server validation errors', async () => {
      vi.mocked(paymentsApi.create).mockRejectedValue({ validation: { AmountReceived: ['Amount exceeds the outstanding balance.'] }, problem: { status: 400 } })
      const { input } = await renderLoaded('Staff')

      await userEvent.type(input('amountReceived')!, '{selectall}500')
      await userEvent.click(submitButton())

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount exceeds the outstanding balance.')
    })

    it('blocks an amount above the total outstanding (incl. upcoming) without calling the API', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}2101')
      expect(screen.getByText('Exceeds total outstanding of ₹2,100.')).toBeInTheDocument()

      await user.click(submitButton())

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount exceeds the total outstanding (₹2,100), including upcoming charges.')
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })

    it('accepts exactly the total outstanding (full advance payment)', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}2100')
      expect(screen.queryByText(/Exceeds total outstanding/)).not.toBeInTheDocument()
      await user.click(submitButton())

      expect(await screen.findByText('Receipt pay-1')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 2100 }))
    })

    it('accepts a balance with paise exactly (the amount inputs allow paise)', async () => {
      // 1000.30 + 250.60 sums to 1250.8999999999999 in floating point.
      vi.mocked(studentsApi.ledger).mockResolvedValue({
        charges: [charge('p1', 'Tuition', 1000.3, PAST), charge('p2', 'Transport', 250.6, PAST)],
        payments: [],
      })
      const { input } = await renderLoaded('Admin')
      const user = userEvent.setup()
      expect(input('amountReceived')).toHaveAttribute('step', '0.01')
      expect(input('concessionGiven')).toHaveAttribute('step', '0.01')

      await user.type(input('amountReceived')!, '{selectall}1250.9')
      expect(screen.queryByText(/Exceeds total outstanding/)).not.toBeInTheDocument()
      await user.click(submitButton())

      expect(await screen.findByText('Receipt pay-1')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 1250.9 }))
    })

    it('pressing Enter in the student search does not record a payment for the student still selected', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()
      await user.type(input('amountReceived')!, '{selectall}500')

      await user.type(screen.getByPlaceholderText('Type name or admission number…'), 'Bela{Enter}')

      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 20))
      })
      expect(paymentsApi.create).not.toHaveBeenCalled()
      expect(screen.getByTestId('location')).toHaveTextContent('/collect-fee')
    })

    it('rejects a zero amount client-side', async () => {
      await renderLoaded('Staff')
      await userEvent.click(submitButton())
      expect(await screen.findByText('Enter an amount')).toBeInTheDocument()
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })
  })

  describe('concessions', () => {
    it('Staff cannot enter a concession and always sends 0', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      expect(screen.queryByText('Concession')).not.toBeInTheDocument()
      expect(input('concessionGiven')).toBeNull()

      await user.type(input('amountReceived')!, '{selectall}500')
      await user.click(submitButton())

      await screen.findByText('Receipt pay-1')
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 500, concessionGiven: 0 }))
    })

    it.each<Role>(['Admin', 'SuperAdmin'])('%s can enter a concession and it is sent', async (role) => {
      const { input } = await renderLoaded(role)
      const user = userEvent.setup()

      expect(screen.getByText('Concession')).toBeInTheDocument()
      await user.type(input('amountReceived')!, '{selectall}500')
      await user.type(input('concessionGiven')!, '{selectall}100')
      await user.click(submitButton())

      await screen.findByText('Receipt pay-1')
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 500, concessionGiven: 100, receivedBy: `${role.toLowerCase()}.cashier` }))
    })

    it('counts the concession towards the outstanding limit', async () => {
      const { input } = await renderLoaded('Admin')
      const user = userEvent.setup()

      await user.type(input('amountReceived')!, '{selectall}2000')
      await user.type(input('concessionGiven')!, '{selectall}200')
      await user.click(submitButton())

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount plus concession exceeds the total outstanding (₹2,100), including upcoming charges.')
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })
  })
})
