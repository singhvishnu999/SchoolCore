import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { schoolsApi, transportFeesApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import { TransportFeesPage } from './TransportFeesPage'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

describe('TransportFeesPage create', () => {
  beforeEach(() => {
    authState.current = makeAuth(makeUser('Admin'))
    vi.mocked(transportFeesApi.list).mockResolvedValue([])
    vi.mocked(schoolsApi.list).mockResolvedValue([])
  })

  it('shows the server error instead of failing silently', async () => {
    vi.mocked(transportFeesApi.create).mockRejectedValue({
      problem: { title: 'One or more validation errors occurred.', status: 400 },
      validation: { Area: ['A route with this area already exists.'] },
    })
    renderWithProviders(<TransportFeesPage />, { route: '/transport-fees' })
    const user = userEvent.setup()
    await screen.findByText('No transport fees')

    await user.type(screen.getByPlaceholderText('e.g. Sasaram Town'), 'Sasaram')
    const fee = screen.getByRole('spinbutton')
    await user.clear(fee)
    await user.type(fee, '500')
    await user.click(screen.getByRole('button', { name: 'Add Transport Fee' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('A route with this area already exists.')
  })
})
