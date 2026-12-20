import { afterEach, describe, expect, it, vi } from 'vitest'
import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios'
import { apiClient, auditLogApi, auth, studentsApi, toPagedResult, usersApi } from './index'

/** Captures requests and answers with `data`. */
function respondWith(data: unknown) {
  const requests: InternalAxiosRequestConfig[] = []
  const adapter: AxiosAdapter = async (config) => {
    requests.push(config)
    return { data, status: 200, statusText: 'OK', headers: {}, config }
  }
  apiClient.defaults.adapter = adapter
  return requests
}

const originalAdapter = apiClient.defaults.adapter

describe('api module', () => {
  afterEach(() => {
    apiClient.defaults.adapter = originalAdapter
    vi.restoreAllMocks()
  })

  it('toPagedResult accepts the paged shape and a legacy plain array', () => {
    expect(toPagedResult({ items: [1], total: 9, page: 2, pageSize: 1 })).toEqual({ items: [1], total: 9, page: 2, pageSize: 1 })
    expect(toPagedResult([1, 2, 3])).toEqual({ items: [1, 2, 3], total: 3, page: 1, pageSize: 50 })
    expect(toPagedResult(undefined, 3, 25)).toEqual({ items: [], total: 0, page: 3, pageSize: 25 })
  })

  it('students list without paging sends no page param; listPaged sends page/pageSize/filters', async () => {
    const requests = respondWith({ items: [], total: 0, page: 2, pageSize: 25 })
    await studentsApi.list({ search: 'a' })
    await studentsApi.listPaged({ page: 2, pageSize: 25, classId: 'c1', status: 'Active', schoolId: 's2' })
    expect(requests[0].params).toEqual({ search: 'a' })
    expect(requests[1].params).toEqual({ page: 2, pageSize: 25, classId: 'c1', status: 'Active', schoolId: 's2' })
  })

  it('audit log list sends paging params and returns the paged result', async () => {
    const requests = respondWith({ items: [{ id: 'a1' }], total: 1, page: 1, pageSize: 50 })
    const result = await auditLogApi.list({ page: 1, pageSize: 50, table: 'Payments' })
    expect(requests[0].url).toBe('/audit-log')
    expect(requests[0].params).toEqual({ page: 1, pageSize: 50, table: 'Payments' })
    expect(result.total).toBe(1)
  })

  it('student import sends dryRun=true only for the dry run and returns the result', async () => {
    // The API's camelCase ImportResult (see openapi.json); a missing dryRun reads as false.
    const requests = respondWith({ importedCount: 2, failedCount: 1, errors: ['Row 2: bad'] })
    const file = new File(['x'], 'a.xlsx')
    const dry = await studentsApi.import(file, 's1', { dryRun: true })
    await studentsApi.import(file, 's1')
    expect(requests[0].params).toEqual({ schoolId: 's1', dryRun: true })
    expect(requests[1].params).toEqual({ schoolId: 's1' })
    expect(dry).toEqual({ importedCount: 2, failedCount: 1, errors: ['Row 2: bad'], dryRun: false })
  })

  it('posts change-password and reset-password with the contract bodies', async () => {
    const requests = respondWith('')
    await auth.changePassword('Old12345', 'New12345')
    await usersApi.resetPassword('u1', 'Reset123')
    expect(requests[0].url).toBe('/auth/change-password')
    expect(JSON.parse(requests[0].data)).toEqual({ currentPassword: 'Old12345', newPassword: 'New12345' })
    expect(requests[1].url).toBe('/users/u1/reset-password')
    expect(JSON.parse(requests[1].data)).toEqual({ newPassword: 'Reset123' })
  })

  it('updates a user with PUT /users/{id} and the {role, schoolId, remarks} body', async () => {
    const requests = respondWith({ id: 'u1', role: 'Admin', schoolId: 's1', username: 'x', active: true })
    const updated = await usersApi.update('u1', { role: 'Admin', schoolId: 's1', remarks: null })
    expect(requests[0].method).toBe('put')
    expect(requests[0].url).toBe('/users/u1')
    expect(JSON.parse(requests[0].data)).toEqual({ role: 'Admin', schoolId: 's1', remarks: null })
    expect(updated.id).toBe('u1')
  })
})
