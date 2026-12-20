import { afterEach, describe, expect, it } from 'vitest'
import type { AxiosAdapter, InternalAxiosRequestConfig } from 'axios'
import { apiClient } from './client'
import { callApi, toUrl } from './contract'

const originalAdapter = apiClient.defaults.adapter

function respondWith(data: unknown) {
  const requests: InternalAxiosRequestConfig[] = []
  const adapter: AxiosAdapter = async (config) => {
    requests.push(config)
    return { data, status: 200, statusText: 'OK', headers: {}, config }
  }
  apiClient.defaults.adapter = adapter
  return requests
}

describe('API contract helpers', () => {
  afterEach(() => {
    apiClient.defaults.adapter = originalAdapter
  })

  it('maps an OpenAPI path to a client URL (baseURL already ends with /api)', () => {
    expect(toUrl('/api/students')).toBe('/students')
    expect(toUrl('/api/students/{id}/charges/{chargeId}', { id: 's1', chargeId: 'c 1' })).toBe('/students/s1/charges/c%201')
    expect(() => toUrl('/api/students/{id}')).toThrow('Missing path parameter "id"')
  })

  it('sends method, URL, query and body through the shared axios client', async () => {
    const requests = respondWith({ id: 'p1' })
    const payment = await callApi('post', '/api/payments/{id}/void', { path: { id: 'p1' }, body: { reason: 'Wrong amount', changedBy: 'me' } })
    await callApi('get', '/api/students', { query: { search: 'a' } })
    await callApi('get', '/api/auth/me')

    expect(payment).toEqual({ id: 'p1' })
    expect(requests[0]).toMatchObject({ method: 'post', url: '/payments/p1/void' })
    expect(JSON.parse(requests[0].data)).toEqual({ reason: 'Wrong amount', changedBy: 'me' })
    expect(requests[1]).toMatchObject({ method: 'get', url: '/students', params: { search: 'a' } })
    expect(requests[2]).toMatchObject({ method: 'get', url: '/auth/me' })
    expect(requests[2].params).toBeUndefined()
    expect(requests[2].data).toBeUndefined()
  })
})
