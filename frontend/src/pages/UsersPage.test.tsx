import { beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { schoolsApi, usersApi } from '@/api'
import { makeAuth, makeUser, renderWithProviders, type MockAuth } from '@/test/utils'
import type { AppUser, Role } from '@/types'
import { UsersPage } from './UsersPage'
import { aSchool, aUser } from '@/test/fixtures'

vi.mock('@/api')

const authState = vi.hoisted(() => ({ current: null as unknown as MockAuth }))
vi.mock('@/context/AuthContext', () => ({ useAuth: () => authState.current }))

// makeUser ids are `user-<role>`, so superadmin.user / admin.user are the signed-in user's own rows.
const users: AppUser[] = [
  aUser({ id: 'u-super', schoolId: null, username: 'root.super', role: 'SuperAdmin', active: true }),
  aUser({ id: 'user-superadmin', schoolId: null, username: 'superadmin.user', role: 'SuperAdmin', active: true }),
  aUser({ id: 'user-admin', schoolId: 'school-1', username: 'admin.user', role: 'Admin', active: true }),
  aUser({ id: 'u-admin', schoolId: 'school-1', username: 'school.admin', role: 'Admin', active: true }),
  aUser({ id: 'u-admin2', schoolId: 'school-2', username: 'other.admin', role: 'Admin', active: true }),
  aUser({ id: 'u-staff', schoolId: 'school-1', username: 'desk.staff', role: 'Staff', active: true, remarks: 'Front desk' }),
  aUser({ id: 'u-staff2', schoolId: 'school-2', username: 'other.staff', role: 'Staff', active: true }),
]

const ACTIONS = ['Edit', 'Reset password', 'Disable', 'Delete']

function renderPage(role: Role) {
  authState.current = makeAuth(makeUser(role))
  return renderWithProviders(<UsersPage />, { route: '/users' })
}

function row(username: string) {
  return screen.getByText(username).closest('tr') as HTMLTableRowElement
}

function expectActions(username: string, visible: boolean) {
  for (const name of ACTIONS) {
    const button = within(row(username)).queryByRole('button', { name })
    if (visible) expect(button, `${name} on ${username}`).toBeInTheDocument()
    else expect(button, `${name} on ${username}`).not.toBeInTheDocument()
  }
}

async function openEdit(username: string) {
  const user = userEvent.setup()
  await screen.findByText(username)
  await user.click(within(row(username)).getByRole('button', { name: 'Edit' }))
  return { user, dialog: screen.getByRole('dialog', { name: `Edit ${username}` }) }
}

describe('UsersPage', () => {
  beforeEach(() => {
    vi.mocked(usersApi.list).mockResolvedValue(users)
    vi.mocked(schoolsApi.list).mockResolvedValue([
      aSchool({ id: 'school-1', name: 'Green Valley Academy' }),
      aSchool({ id: 'school-2', name: 'Hill Top School' }),
    ])
    vi.mocked(usersApi.resetPassword).mockResolvedValue(undefined)
    vi.mocked(usersApi.create).mockResolvedValue(aUser())
    vi.mocked(usersApi.update).mockImplementation(async (id, input) => ({ ...users.find((u) => u.id === id)!, ...input, schoolId: input.schoolId ?? null, remarks: input.remarks ?? null }))
  })

  describe('row actions', () => {
    it('SuperAdmin gets every action on everyone except their own row', async () => {
      renderPage('SuperAdmin')
      await screen.findByText('root.super')
      for (const u of users) expectActions(u.username, u.id !== 'user-superadmin')
    })

    it('Admin gets actions only on Staff of their own school', async () => {
      renderPage('Admin')
      await screen.findByText('desk.staff')
      expectActions('desk.staff', true)
      for (const name of ['admin.user', 'school.admin']) {
        expectActions(name, false)
      }
    })

    it('Admin never sees users of another school or SuperAdmins, nor the school list', async () => {
      renderPage('Admin')
      await screen.findByText('desk.staff')
      for (const name of ['root.super', 'superadmin.user', 'other.admin', 'other.staff']) {
        expect(screen.queryByText(name)).not.toBeInTheDocument()
      }
      expect(schoolsApi.list).not.toHaveBeenCalled()
      expect(screen.queryByText('Hill Top School')).not.toBeInTheDocument()
    })

    it('Staff cannot open the page at all', () => {
      renderPage('Staff')
      expect(screen.getByText('Restricted')).toBeInTheDocument()
      expect(usersApi.list).not.toHaveBeenCalled()
    })
  })

  describe('edit user', () => {
    it('SuperAdmin changes role and school; the users list is refetched', async () => {
      renderPage('SuperAdmin')
      const { user, dialog } = await openEdit('desk.staff')
      expect(within(dialog).getByText(/signs the user out/)).toBeInTheDocument()
      expect(within(dialog).getByLabelText('Remarks')).toHaveValue('Front desk')

      await user.selectOptions(within(dialog).getByLabelText('Role'), 'Admin')
      await user.selectOptions(within(dialog).getByLabelText('School'), 'school-2')
      await user.clear(within(dialog).getByLabelText('Remarks'))
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

      expect(await screen.findByText('Updated desk.staff.')).toBeInTheDocument()
      expect(usersApi.update).toHaveBeenCalledWith('u-staff', { role: 'Admin', schoolId: 'school-2', remarks: null })
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
      expect(usersApi.list).toHaveBeenCalledTimes(2)
      expect(authState.current.refreshUser).not.toHaveBeenCalled()
    })

    it('SuperAdmin promoting to SuperAdmin hides the school and sends schoolId null', async () => {
      renderPage('SuperAdmin')
      const { user, dialog } = await openEdit('school.admin')
      expect(within(dialog).getByLabelText('School')).toHaveValue('school-1')

      await user.selectOptions(within(dialog).getByLabelText('Role'), 'SuperAdmin')
      expect(within(dialog).queryByLabelText('School')).not.toBeInTheDocument()
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

      await screen.findByText('Updated school.admin.')
      expect(usersApi.update).toHaveBeenCalledWith('u-admin', { role: 'SuperAdmin', schoolId: null, remarks: null })
    })

    it('SuperAdmin demoting a SuperAdmin must pick a school', async () => {
      renderPage('SuperAdmin')
      const { user, dialog } = await openEdit('root.super')
      await user.selectOptions(within(dialog).getByLabelText('Role'), 'Staff')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))
      expect(within(dialog).getByText('Select a school for Admin and Staff users.')).toBeInTheDocument()
      expect(usersApi.update).not.toHaveBeenCalled()

      await user.selectOptions(within(dialog).getByLabelText('School'), 'school-1')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))
      await screen.findByText('Updated root.super.')
      expect(usersApi.update).toHaveBeenCalledWith('u-super', { role: 'Staff', schoolId: 'school-1', remarks: null })
    })

    it('Admin edit dialog offers only Remarks and keeps role/school unchanged', async () => {
      renderPage('Admin')
      const { user, dialog } = await openEdit('desk.staff')
      expect(within(dialog).queryByRole('combobox')).not.toBeInTheDocument()
      expect(within(dialog).queryByLabelText('School')).not.toBeInTheDocument()
      expect(within(dialog).queryByText(/signs the user out/)).not.toBeInTheDocument()
      expect(within(dialog).getByTestId('eu-role-readonly')).toHaveTextContent('Staff')

      await user.clear(within(dialog).getByLabelText('Remarks'))
      await user.type(within(dialog).getByLabelText('Remarks'), 'Night shift')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

      await screen.findByText('Updated desk.staff.')
      expect(usersApi.update).toHaveBeenCalledWith('u-staff', { role: 'Staff', schoolId: 'school-1', remarks: 'Night shift' })
    })

    it('shows a 400 general error (e.g. last active SuperAdmin) inside the dialog', async () => {
      vi.mocked(usersApi.update).mockRejectedValue({
        problem: { title: 'One or more validation errors occurred.', status: 400 },
        validation: { general: ['At least one active SuperAdmin must remain.'] },
      })
      renderPage('SuperAdmin')
      const { user, dialog } = await openEdit('root.super')
      await user.selectOptions(within(dialog).getByLabelText('Role'), 'Admin')
      await user.selectOptions(within(dialog).getByLabelText('School'), 'school-1')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

      expect(await within(dialog).findByRole('alert')).toHaveTextContent('At least one active SuperAdmin must remain.')
      expect(screen.getByRole('dialog')).toBeInTheDocument()
    })

    it('shows 400 field errors next to the role / school fields', async () => {
      vi.mocked(usersApi.update).mockRejectedValue({
        problem: { title: 'One or more validation errors occurred.', status: 400 },
        validation: { schoolId: ['School not found.'], role: ['Invalid role.'] },
      })
      renderPage('SuperAdmin')
      const { user, dialog } = await openEdit('desk.staff')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))

      expect(await within(dialog).findByText('School not found.')).toBeInTheDocument()
      expect(within(dialog).getByText('Invalid role.')).toBeInTheDocument()
      expect(within(dialog).getByLabelText('School')).toHaveAttribute('aria-invalid', 'true')
    })

    it('shows a 403 from the server inside the dialog', async () => {
      vi.mocked(usersApi.update).mockRejectedValue({ problem: { title: 'Forbidden', status: 403 } })
      renderPage('Admin')
      const { user, dialog } = await openEdit('desk.staff')
      await user.click(within(dialog).getByRole('button', { name: 'Save changes' }))
      expect(await within(dialog).findByRole('alert')).toHaveTextContent('Forbidden')
    })
  })

  describe('create user role and school', () => {
    it('Admin can only create Staff in their own school', async () => {
      renderPage('Admin')
      const user = userEvent.setup()
      await screen.findByText('desk.staff')

      const roleSelect = screen.getByLabelText('Role')
      expect(within(roleSelect).getAllByRole('option').map((o) => o.textContent)).toEqual(['Staff'])
      expect(screen.queryByLabelText('School')).not.toBeInTheDocument()

      await user.type(screen.getByLabelText('Username'), 'new.staff')
      await user.type(screen.getByLabelText('Password (required)'), 'Strong123')
      await user.click(screen.getByRole('button', { name: 'Add User' }))
      // No schoolId is sent: the API puts the new user in the Admin's own school.
      expect(vi.mocked(usersApi.create).mock.calls[0][0]).toMatchObject({ role: 'Staff', schoolId: null })
    })

    it('SuperAdmin picks any role; school is required unless the role is SuperAdmin', async () => {
      renderPage('SuperAdmin')
      const user = userEvent.setup()
      await screen.findByText('desk.staff')

      expect(within(screen.getByLabelText('Role')).getAllByRole('option').map((o) => o.textContent)).toEqual(['SuperAdmin', 'Admin', 'Staff'])
      await user.type(screen.getByLabelText('Username'), 'new.admin')
      await user.type(screen.getByLabelText('Password (required)'), 'Strong123')
      await user.selectOptions(screen.getByLabelText('Role'), 'Admin')
      const add = screen.getByRole('button', { name: 'Add User' })
      expect(add).toBeDisabled()

      await user.selectOptions(screen.getByLabelText('School'), 'school-2')
      expect(add).toBeEnabled()
      await user.click(add)
      expect(vi.mocked(usersApi.create).mock.calls[0][0]).toMatchObject({ username: 'new.admin', role: 'Admin', schoolId: 'school-2' })

      await user.selectOptions(screen.getByLabelText('Role'), 'SuperAdmin')
      expect(screen.queryByLabelText('School')).not.toBeInTheDocument()
      await user.type(screen.getByLabelText('Username'), 'new.root')
      await user.type(screen.getByLabelText('Password (required)'), 'Strong123')
      await user.click(screen.getByRole('button', { name: 'Add User' }))
      expect(vi.mocked(usersApi.create).mock.calls[1][0]).toMatchObject({ username: 'new.root', role: 'SuperAdmin', schoolId: null })
    })
  })

  describe('reset password flow', () => {
    it('validates the new password, calls the API and shows success', async () => {
      renderPage('Admin')
      const user = userEvent.setup()
      await screen.findByText('desk.staff')
      await user.click(within(row('desk.staff')).getByRole('button', { name: 'Reset password' }))

      const dialog = screen.getByRole('dialog', { name: 'Reset password for desk.staff' })
      await user.type(within(dialog).getByLabelText('New password'), 'weak')
      await user.click(within(dialog).getByRole('button', { name: 'Reset password' }))
      expect(within(dialog).getByText(/at least 8 characters/)).toBeInTheDocument()
      expect(usersApi.resetPassword).not.toHaveBeenCalled()

      await user.clear(within(dialog).getByLabelText('New password'))
      await user.type(within(dialog).getByLabelText('New password'), 'Fresh1234')
      await user.type(within(dialog).getByLabelText('Confirm new password'), 'Fresh1234')
      await user.click(within(dialog).getByRole('button', { name: 'Reset password' }))

      expect(await screen.findByText('Password reset for desk.staff.')).toBeInTheDocument()
      expect(usersApi.resetPassword).toHaveBeenCalledWith('u-staff', 'Fresh1234')
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    })

    it('shows the server error (e.g. 403) inside the dialog', async () => {
      vi.mocked(usersApi.resetPassword).mockRejectedValue({ problem: { title: 'Forbidden', status: 403 } })
      renderPage('SuperAdmin')
      const user = userEvent.setup()
      await screen.findByText('desk.staff')
      await user.click(within(row('desk.staff')).getByRole('button', { name: 'Reset password' }))

      const dialog = screen.getByRole('dialog')
      await user.type(within(dialog).getByLabelText('New password'), 'Fresh1234')
      await user.type(within(dialog).getByLabelText('Confirm new password'), 'Fresh1234')
      await user.click(within(dialog).getByRole('button', { name: 'Reset password' }))

      expect(await within(dialog).findByRole('alert')).toHaveTextContent('Forbidden')
    })
  })

  describe('create user password', () => {
    it('labels the password as required and keeps Add User disabled until it meets the rules', async () => {
      renderPage('Admin')
      const user = userEvent.setup()
      await screen.findByText('desk.staff')

      expect(screen.getByLabelText('Password (required)')).toBeRequired()
      expect(screen.queryByPlaceholderText('Optional')).not.toBeInTheDocument()

      await user.type(screen.getByLabelText('Username'), 'new.staff')
      const add = screen.getByRole('button', { name: 'Add User' })
      expect(add).toBeDisabled()

      await user.type(screen.getByLabelText('Password (required)'), 'weakpass')
      expect(add).toBeDisabled()
      expect(screen.getByText('Password must contain an uppercase letter.')).toBeInTheDocument()

      await user.clear(screen.getByLabelText('Password (required)'))
      await user.type(screen.getByLabelText('Password (required)'), 'Strong123')
      expect(add).toBeEnabled()
      await user.click(add)
      expect(vi.mocked(usersApi.create).mock.calls[0][0]).toMatchObject({ username: 'new.staff', password: 'Strong123', schoolId: null })
    })
  })

  describe('toggle / delete errors', () => {
    it('shows the server message when disabling fails (e.g. yourself / last SuperAdmin)', async () => {
      vi.mocked(usersApi.setActive).mockRejectedValue({
        problem: { title: 'One or more validation errors occurred.', status: 400 },
        validation: { active: ['You cannot disable your own account.'] },
      })
      renderPage('SuperAdmin')
      const user = userEvent.setup()
      await screen.findByText('root.super')
      await user.click(within(row('root.super')).getByRole('button', { name: 'Disable' }))
      expect(await screen.findByText('You cannot disable your own account.')).toBeInTheDocument()
    })

    it('shows the server message when deleting fails', async () => {
      vi.mocked(usersApi.delete).mockRejectedValue({ problem: { detail: 'Cannot delete the last SuperAdmin.' } })
      renderPage('SuperAdmin')
      const user = userEvent.setup()
      await screen.findByText('root.super')
      await user.click(within(row('root.super')).getByRole('button', { name: 'Delete' }))
      await user.click(screen.getByRole('button', { name: 'Confirm' }))
      expect(await screen.findByText('Cannot delete the last SuperAdmin.')).toBeInTheDocument()
    })
  })
})
