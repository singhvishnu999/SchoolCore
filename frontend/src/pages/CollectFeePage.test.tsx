import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Route, useLocation, useParams } from 'react-router-dom'
import { paymentsApi, studentsApi } from '@/api'
import { deferred, makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { AUTO_PRINT_KEY } from '@/lib/devicePrefs'
import type { Payment, Role, Student } from '@/types'
import { CollectFeePage } from './CollectFeePage'
import { aCharge, aPayment, aStudent } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

const STUDENT_ID = 'stu-1'
const PAST = '2020-04-10'
const FUTURE = '2099-04-10'

function makeStudent(id: string, name: string, admissionNo: number, overrides: Partial<Student> = {}): Student {
  return aStudent({
    id, schoolId: 'school-1', name, admissionNo, classId: 'cls-5', className: 'Class 5', transportOpted: false,
    fatherName: `Father of ${name}`, motherName: 'Sita Devi', status: 'Active', ...overrides,
  })
}

const student = makeStudent(STUDENT_ID, 'Aarav Kumar', 101, { fatherName: 'Raj Kumar' })
const bela = makeStudent('stu-2', 'Bela Sharma', 102)
const belinda = makeStudent('stu-3', 'Belinda Rai', 103, { status: 'Left' })
const studentsById: Record<string, Student> = { [student.id]: student, [bela.id]: bela, [belinda.id]: belinda }

function charge(id: string, chargeTypeName: string, amount: number, dueDate: string, status: 'Active' | 'Voided' = 'Active') {
  return aCharge({ id, schoolId: 'school-1', studentId: STUDENT_ID, chargeTypeId: `t-${chargeTypeName}`, chargeTypeName, amount, dueDate, academicYear: '2026-27', status })
}

function payment(id: string, status: 'Active' | 'Voided', allocations: [string, number][]) {
  return aPayment({
    id,
    status,
    amountReceived: allocations.reduce((sum, [, amt]) => sum + amt, 0),
    allocations: allocations.map(([studentChargeId, amountApplied], i) => ({ id: `${id}-a${i}`, studentChargeId, chargeTypeName: 'Tuition', amountApplied })),
  })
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
  const { search } = useLocation()
  return <p>Receipt {id}{search}</p>
}

type RouteArg = string | { pathname: string; state?: unknown }

function renderPage(role: Role, route: RouteArg = { pathname: '/collect-fee', state: { studentId: STUDENT_ID } }) {
  authState.current = makeAuth(makeUser(role, { username: `${role.toLowerCase()}.cashier` }))
  const view = renderWithProviders(<CollectFeePage />, {
    route,
    path: '/collect-fee',
    extraRoutes: <Route path="/receipts/:id" element={<ReceiptStub />} />,
  })
  const input = (name: string) => view.container.querySelector<HTMLInputElement>(`input[name="${name}"]`)
  const form = () => view.container.querySelector('form')!
  return { ...view, input, form }
}

async function renderLoaded(role: Role, route?: RouteArg) {
  const view = renderPage(role, route)
  // Wait for the ledger-derived breakdown and the pre-filled amount, not just the student header.
  await screen.findByText('Total outstanding')
  await waitFor(() => expect(view.input('amountReceived')).toHaveValue(1100))
  return view
}

function rowValue(label: string) {
  const labelEl = screen.getByText(label, { selector: 'span' })
  return within(labelEl.parentElement as HTMLElement).getAllByText(/₹/).at(-1)?.textContent
}

const submitButton = () => screen.getByRole('button', { name: 'Collect Fee & Generate Receipt' })
const confirmButton = () => screen.getByRole('button', { name: /Confirm & Save|Saving…/ })
const searchBox = () => screen.getByRole('combobox', { name: 'Find student' })
const resultOptions = async () => within(await screen.findByRole('listbox', { name: 'Matching students' })).getAllByRole('option')
const currentOptions = () => within(screen.getByRole('listbox', { name: 'Matching students' })).getAllByRole('option')

/** Replaces a field's value the way a cashier would (jsdom cannot select-all a number input's text). */
async function retype(user: Pick<typeof userEvent, 'clear' | 'type'>, element: HTMLInputElement, text: string) {
  await user.clear(element)
  await user.type(element, text)
}

/** Review, then confirm: the two explicit steps of recording a payment. */
async function collect(user: ReturnType<typeof userEvent.setup>) {
  await user.click(submitButton())
  await user.click(await screen.findByRole('button', { name: 'Confirm & Save' }))
}

describe('CollectFeePage', () => {
  beforeEach(() => {
    localStorage.clear()
    vi.mocked(studentsApi.get).mockImplementation(async (id: string) => {
      if (studentsById[id]) return studentsById[id]
      throw { problem: { status: 404, title: 'Not Found' } }
    })
    vi.mocked(studentsApi.feeStatus).mockImplementation(async (id: string) => ({ studentId: id, academicYear: '2026-27', totalDue: 1500, totalPaid: 400, balance: 1100 }))
    vi.mocked(studentsApi.ledger).mockResolvedValue(ledger)
    vi.mocked(studentsApi.listPaged).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 })
    vi.mocked(paymentsApi.create).mockImplementation(async (input) => aPayment({
      id: 'pay-1',
      receiptNo: 'RPS-00042',
      amountReceived: input.amountReceived,
      mode: input.mode,
      studentName: 'Aarav Kumar',
    }))
  })

  afterEach(() => {
    localStorage.clear()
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

    it('breaks the due-now amount down by fee type and by charge (only charges due to date)', async () => {
      await renderLoaded('Staff')

      // Tuition: only the past-due April charge (600 left); the future one is upcoming.
      expect(rowValue('Tuition')).toBe('₹600')
      // Transport: the voided payment no longer settles it.
      expect(rowValue('Transport')).toBe('₹500')
      // The voided Exam Fee charge is not owed at all.
      expect(screen.queryByText('Exam Fee')).not.toBeInTheDocument()
      // Per charge, by month.
      expect(rowValue('Apr 2020')).toBe('₹600')
      expect(rowValue('May 2020')).toBe('₹500')
      expect(screen.queryByText('Apr 2099')).not.toBeInTheDocument()
    })

    it('shows the server fee-status balance as the headline "Due Now"', async () => {
      await renderLoaded('Staff')
      const headline = screen.getByText('Due Now').nextElementSibling
      expect(headline).toHaveTextContent('₹1,100')
    })

    it('shows the student details', async () => {
      await renderLoaded('Staff')
      expect(screen.getByText('Adm. No. 101 · Class 5')).toBeInTheDocument()
      expect(screen.getByText('Father: Raj Kumar · Mother: Sita Devi')).toBeInTheDocument()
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
      await retype(userEvent, input('amountReceived')!, '1500')
      expect(screen.getByText('₹400 will be applied in advance to upcoming charges.')).toBeInTheDocument()
    })
  })

  describe('amount pre-fill', () => {
    it('pre-fills the amount with what is due now and focuses it', async () => {
      const { input } = await renderLoaded('Staff')
      expect(input('amountReceived')).toHaveValue(1100)
      expect(input('amountReceived')).toHaveFocus()
    })

    it('does not overwrite an amount the cashier already typed', async () => {
      const status = deferred<{ studentId: string; academicYear: string; totalDue: number; totalPaid: number; balance: number }>()
      vi.mocked(studentsApi.feeStatus).mockReturnValue(status.promise)
      const { input } = renderPage('Staff')
      await screen.findByText('Total outstanding')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '500')
      await act(async () => status.resolve({ studentId: STUDENT_ID, academicYear: '2026-27', totalDue: 1500, totalPaid: 400, balance: 1100 }))

      await waitFor(() => expect(screen.getByText('Due Now').nextElementSibling).toHaveTextContent('₹1,100'))
      expect(input('amountReceived')).toHaveValue(500)
    })
  })

  describe('student search', () => {
    beforeEach(() => {
      vi.mocked(studentsApi.listPaged).mockImplementation(async ({ search }) => {
        const items = [bela, belinda].filter((s) => s.name.toLowerCase().includes(String(search).toLowerCase()) || String(s.admissionNo) === search)
        return { items, total: items.length, page: 1, pageSize: 20 }
      })
    })

    it('opens focused on the search when no student is preselected', async () => {
      renderPage('Staff', '/collect-fee')
      expect(searchBox()).toHaveFocus()
      expect(screen.getByText(/Search for a student by name or admission number/)).toBeInTheDocument()
      expect(submitButton()).toBeDisabled()
    })

    it('searches (debounced, one page) by name or admission number and lists the matches', async () => {
      renderPage('Staff', '/collect-fee')
      const user = userEvent.setup()

      await user.type(searchBox(), 'Bel')

      const options = await resultOptions()
      expect(options.map((o) => o.textContent)).toEqual([
        expect.stringContaining('Bela Sharma · Adm. No. 102'),
        expect.stringContaining('Belinda Rai · Adm. No. 103'),
      ])
      expect(options[1]).toHaveTextContent('Left')
      // Debounced: one request for the final text, not one per keystroke.
      expect(studentsApi.listPaged).toHaveBeenCalledTimes(1)
      expect(studentsApi.listPaged).toHaveBeenCalledWith({ search: 'Bel', page: 1, pageSize: 20 })
    })

    it('Up/Down move through the results and Enter picks the highlighted student', async () => {
      const { input } = renderPage('Staff', '/collect-fee')
      const user = userEvent.setup()

      await user.type(searchBox(), 'Bel')
      const options = await resultOptions()
      expect(options[0]).toHaveAttribute('aria-selected', 'true')

      await user.keyboard('{ArrowDown}')
      expect(currentOptions()[1]).toHaveAttribute('aria-selected', 'true')
      expect(searchBox()).toHaveAttribute('aria-activedescendant', currentOptions()[1].id)
      await user.keyboard('{ArrowDown}') // stays on the last one
      await user.keyboard('{ArrowUp}{ArrowDown}{Enter}')

      expect(await screen.findByText('Belinda Rai')).toBeInTheDocument()
      expect(studentsApi.get).toHaveBeenCalledWith('stu-3')
      expect(searchBox()).toHaveValue('')
      expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
      await waitFor(() => expect(input('amountReceived')).toHaveFocus())
    })

    it('Enter typed before the results arrive picks the first match once they do', async () => {
      renderPage('Staff', '/collect-fee')
      const user = userEvent.setup()

      await user.type(searchBox(), '102{Enter}')

      expect(await screen.findByText('Bela Sharma')).toBeInTheDocument()
      expect(studentsApi.get).toHaveBeenCalledWith('stu-2')
    })

    it('Esc clears the search', async () => {
      renderPage('Staff', '/collect-fee')
      const user = userEvent.setup()

      await user.type(searchBox(), 'Bel')
      await resultOptions()
      await user.keyboard('{Escape}')

      expect(searchBox()).toHaveValue('')
      expect(screen.queryByRole('listbox')).not.toBeInTheDocument()
    })

    it('says when nothing matches', async () => {
      renderPage('Staff', '/collect-fee')
      await userEvent.type(searchBox(), 'Zed')
      expect(await screen.findByText('No student matches “Zed”.')).toBeInTheDocument()
    })

    it('a mouse click on a result picks that student', async () => {
      renderPage('Staff', '/collect-fee')
      const user = userEvent.setup()
      await user.type(searchBox(), 'Bel')
      await user.click(await screen.findByRole('option', { name: /Bela Sharma/ }))
      expect(await screen.findByText('Bela Sharma')).toBeInTheDocument()
    })

    it('"/" focuses the search when not typing in a field, F2 focuses it from anywhere', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      // Typing "/" into a field types it there.
      await user.click(input('remarks')!)
      await user.keyboard('/')
      expect(input('remarks')).toHaveValue('/')
      expect(searchBox()).not.toHaveFocus()

      await user.keyboard('{F2}')
      expect(searchBox()).toHaveFocus()

      ;(document.activeElement as HTMLElement).blur()
      await user.keyboard('/')
      expect(searchBox()).toHaveFocus()
      expect(searchBox()).toHaveValue('')
    })

    it('picking another student resets the amount and remarks', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()
      await user.type(input('remarks')!, 'for Aarav')

      await user.type(searchBox(), 'Bela{Enter}')

      expect(await screen.findByText('Bela Sharma')).toBeInTheDocument()
      // "Bela Sharma" can show in the results list before Enter's deferred pick lands, so wait for the selection itself.
      await waitFor(() => expect(input('remarks')).toHaveValue(''))
      await waitFor(() => expect(input('amountReceived')).toHaveValue(1100))
    })
  })

  describe('preselected student', () => {
    it('opens with ?studentId= preselected', async () => {
      await renderLoaded('Staff', '/collect-fee?studentId=stu-2')
      expect(screen.getByText('Bela Sharma')).toBeInTheDocument()
      expect(studentsApi.get).toHaveBeenCalledWith('stu-2')
      expect(studentsApi.feeStatus).toHaveBeenCalledWith('stu-2')
    })

    it('an unknown or other-school student id says "not found" and cannot be paid', async () => {
      renderPage('Staff', '/collect-fee?studentId=other-school-student')
      expect(await screen.findByText(/Student not found/)).toBeInTheDocument()
      expect(submitButton()).toBeDisabled()
    })
  })

  describe('submitting a payment', () => {
    it('asks for confirmation, then posts the payment and shows the receipt number and amount', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '1100')
      await user.selectOptions(screen.getByRole('combobox', { name: 'Payment Mode' }), 'UPI')
      await user.type(input('remarks')!, 'April dues')
      await user.click(submitButton())

      const confirmation = screen.getByRole('group', { name: 'Confirm payment' })
      expect(confirmation).toHaveTextContent('Collect ₹1,100 by UPI from Aarav Kumar (Adm. No. 101)?')
      expect(confirmation).toHaveTextContent('Remarks: April dues')
      expect(paymentsApi.create).not.toHaveBeenCalled()
      // The fields cannot change under the confirmation.
      expect(input('amountReceived')).toBeDisabled()

      await user.click(confirmButton())

      const success = await screen.findByRole('status')
      expect(success).toHaveTextContent('Payment recorded')
      expect(success).toHaveTextContent('₹1,100')
      expect(success).toHaveTextContent('Receipt No. RPS-00042')
      expect(screen.getByRole('button', { name: 'Print receipt' })).toHaveFocus()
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

    it('is fully keyboard driven: Enter reviews, Esc goes back, Enter confirms', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '700{Enter}')
      await waitFor(() => expect(confirmButton()).toHaveFocus())
      await user.keyboard('{Escape}')
      expect(screen.queryByRole('group', { name: 'Confirm payment' })).not.toBeInTheDocument()
      await waitFor(() => expect(input('amountReceived')).toHaveFocus())
      expect(paymentsApi.create).not.toHaveBeenCalled()

      await user.keyboard('{Enter}')
      await waitFor(() => expect(confirmButton()).toHaveFocus())
      await user.keyboard('{Enter}')

      expect(await screen.findByText('Payment recorded')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 700 }))
    })

    it('a held-down Enter (key repeat) does not confirm by itself', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()
      await retype(user, input('amountReceived')!, '700{Enter}')
      await waitFor(() => expect(confirmButton()).toHaveFocus())

      fireEvent.keyDown(confirmButton(), { key: 'Enter', repeat: true })
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 20))
      })
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })

    it('"Print receipt" opens the receipt in print mode', async () => {
      await renderLoaded('Staff')
      const user = userEvent.setup()
      await collect(user)

      await user.click(await screen.findByRole('button', { name: 'Print receipt' }))
      expect(await screen.findByText('Receipt pay-1?print=1')).toBeInTheDocument()
    })

    it('"Next student" resets the form and focuses the search', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()
      await collect(user)

      await user.click(await screen.findByRole('button', { name: 'Next student' }))

      expect(searchBox()).toHaveFocus()
      expect(screen.queryByText('Aarav Kumar')).not.toBeInTheDocument()
      expect(screen.getByText(/Search for a student by name or admission number/)).toBeInTheDocument()
      expect(input('amountReceived')).toHaveValue(0)
      expect(submitButton()).toBeDisabled()
      expect(screen.getByTestId('location')).toHaveTextContent('/collect-fee')
    })

    it('with auto-print on, saving goes straight to the receipt and prints it', async () => {
      localStorage.setItem(AUTO_PRINT_KEY, '1')
      await renderLoaded('Staff')
      const user = userEvent.setup()
      expect(screen.getByRole('checkbox', { name: /Print the receipt automatically/ })).toBeChecked()

      await collect(user)

      expect(await screen.findByText('Receipt pay-1?print=1')).toBeInTheDocument()
    })

    it('remembers the auto-print choice on this computer', async () => {
      await renderLoaded('Staff')
      const toggle = screen.getByRole('checkbox', { name: /Print the receipt automatically/ })
      expect(toggle).not.toBeChecked()

      await userEvent.click(toggle)
      expect(localStorage.getItem(AUTO_PRINT_KEY)).toBe('1')
      await userEvent.click(toggle)
      expect(localStorage.getItem(AUTO_PRINT_KEY)).toBe('0')
    })

    it('a double click on Confirm only records the payment once', async () => {
      const pending = deferred<Payment>()
      vi.mocked(paymentsApi.create).mockReturnValue(pending.promise)
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '500')
      await user.click(submitButton())
      await user.dblClick(confirmButton())

      await waitFor(() => expect(confirmButton()).toHaveTextContent('Saving…'))
      expect(confirmButton()).toBeDisabled()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)

      await act(async () => pending.resolve(aPayment({ id: 'pay-1', receiptNo: 'RPS-00042', amountReceived: 500 })))
      expect(await screen.findByText('Payment recorded')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)
    })

    it('back-to-back confirmations (e.g. Enter + click) only record the payment once', async () => {
      const pending = deferred<Payment>()
      vi.mocked(paymentsApi.create).mockReturnValue(pending.promise)
      const { input, form } = await renderLoaded('Staff')

      fireEvent.change(input('amountReceived')!, { target: { value: '500' } })
      fireEvent.submit(form())
      await screen.findByRole('group', { name: 'Confirm payment' })
      // Bypasses the disabled button entirely: only the synchronous in-flight guard can stop the second post.
      fireEvent.submit(form())
      fireEvent.submit(form())
      fireEvent.submit(form())

      await waitFor(() => expect(paymentsApi.create).toHaveBeenCalled())
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 20))
      })
      expect(paymentsApi.create).toHaveBeenCalledTimes(1)

      await act(async () => pending.resolve(aPayment({ id: 'pay-1', receiptNo: 'RPS-00042', amountReceived: 500 })))
      expect(await screen.findByText('Payment recorded')).toBeInTheDocument()
    })

    it('allows retrying after a failed request', async () => {
      vi.mocked(paymentsApi.create)
        .mockRejectedValueOnce({ problem: { title: 'Payment service unavailable' } })
        .mockResolvedValueOnce(aPayment({ id: 'pay-2', receiptNo: 'RPS-00043', amountReceived: 500 }))
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '500')
      await collect(user)
      expect(await screen.findByRole('alert')).toHaveTextContent('Payment service unavailable')

      await collect(user)
      expect(await screen.findByText('Receipt No.')).toHaveTextContent('Receipt No. RPS-00043')
      expect(paymentsApi.create).toHaveBeenCalledTimes(2)
    })

    it('shows server validation errors', async () => {
      vi.mocked(paymentsApi.create).mockRejectedValue({ validation: { AmountReceived: ['Amount exceeds the outstanding balance.'] }, problem: { status: 400 } })
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '500')
      await collect(user)

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount exceeds the outstanding balance.')
    })

    it('blocks an amount above the total outstanding (incl. upcoming) without calling the API', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '2101')
      expect(screen.getByText('Exceeds total outstanding of ₹2,100.')).toBeInTheDocument()

      await user.click(submitButton())

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount exceeds the total outstanding (₹2,100), including upcoming charges.')
      expect(screen.queryByRole('group', { name: 'Confirm payment' })).not.toBeInTheDocument()
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })

    it('accepts exactly the total outstanding (full advance payment)', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '2100')
      expect(screen.queryByText(/Exceeds total outstanding/)).not.toBeInTheDocument()
      await collect(user)

      expect(await screen.findByText('Payment recorded')).toBeInTheDocument()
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

      await retype(user, input('amountReceived')!, '1250.9')
      expect(screen.queryByText(/Exceeds total outstanding/)).not.toBeInTheDocument()
      await collect(user)

      expect(await screen.findByText('Payment recorded')).toBeInTheDocument()
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 1250.9 }))
    })

    it('pressing Enter in the student search does not record a payment for the student still selected', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()
      await retype(user, input('amountReceived')!, '500')

      await user.type(screen.getByPlaceholderText('Type name or admission number…'), 'Bela{Enter}')

      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 400))
      })
      expect(paymentsApi.create).not.toHaveBeenCalled()
      expect(screen.queryByRole('group', { name: 'Confirm payment' })).not.toBeInTheDocument()
      expect(screen.getByTestId('location')).toHaveTextContent('/collect-fee')
    })

    it('rejects a zero amount client-side', async () => {
      const { input } = await renderLoaded('Staff')
      await retype(userEvent, input('amountReceived')!, '0')
      await userEvent.click(submitButton())
      expect(await screen.findByText('Enter an amount')).toBeInTheDocument()
      expect(screen.queryByRole('group', { name: 'Confirm payment' })).not.toBeInTheDocument()
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })
  })

  describe('concessions', () => {
    it('Staff cannot enter a concession and always sends 0', async () => {
      const { input } = await renderLoaded('Staff')
      const user = userEvent.setup()

      expect(screen.queryByText('Concession')).not.toBeInTheDocument()
      expect(input('concessionGiven')).toBeNull()

      await retype(user, input('amountReceived')!, '500')
      await collect(user)

      await screen.findByText('Payment recorded')
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 500, concessionGiven: 0 }))
    })

    it.each<Role>(['Admin', 'SuperAdmin'])('%s can enter a concession and it is sent', async (role) => {
      const { input } = await renderLoaded(role)
      const user = userEvent.setup()

      expect(screen.getByText('Concession')).toBeInTheDocument()
      await retype(user, input('amountReceived')!, '500')
      await retype(user, input('concessionGiven')!, '100')
      await user.click(submitButton())
      expect(screen.getByRole('group', { name: 'Confirm payment' })).toHaveTextContent('Concession: ₹100')
      await user.click(confirmButton())

      await screen.findByText('Payment recorded')
      expect(paymentsApi.create).toHaveBeenCalledWith(expect.objectContaining({ amountReceived: 500, concessionGiven: 100, receivedBy: `${role.toLowerCase()}.cashier` }))
    })

    it('counts the concession towards the outstanding limit', async () => {
      const { input } = await renderLoaded('Admin')
      const user = userEvent.setup()

      await retype(user, input('amountReceived')!, '2000')
      await retype(user, input('concessionGiven')!, '200')
      await user.click(submitButton())

      expect(await screen.findByRole('alert')).toHaveTextContent('Amount plus concession exceeds the total outstanding (₹2,100), including upcoming charges.')
      expect(paymentsApi.create).not.toHaveBeenCalled()
    })
  })
})
