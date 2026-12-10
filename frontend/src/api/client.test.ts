import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { AxiosAdapter } from 'axios'
import { apiClient } from './client'
import { LOGOUT_EVENT } from '@/lib/authStorage'

/** Adapter that fails the request with the given HTTP status and body (or a network error). */
function failWith(status?: number, data?: unknown): AxiosAdapter {
  return (config) => {
    const error = Object.assign(new Error(status ? `Request failed with status ${status}` : 'Network Error'), {
      config,
      isAxiosError: true,
      response: status ? { status, data, headers: {}, config, statusText: '' } : undefined,
    })
    return Promise.reject(error)
  }
}

describe('apiClient response interceptor', () => {
  let assign: ReturnType<typeof vi.fn>
  let logoutListener: ReturnType<typeof vi.fn>
  let problemListener: ReturnType<typeof vi.fn>

  function stubLocation(pathname: string) {
    assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, pathname, assign })
  }

  beforeEach(() => {
    logoutListener = vi.fn()
    problemListener = vi.fn()
    window.addEventListener(LOGOUT_EVENT, logoutListener)
    window.addEventListener('apiProblem', problemListener)
  })

  afterEach(() => {
    window.removeEventListener(LOGOUT_EVENT, logoutListener)
    window.removeEventListener('apiProblem', problemListener)
  })

  describe('401 Unauthorized', () => {
    it('signs the app out without a full-page reload, so the login can return to the current page', async () => {
      stubLocation('/students/stu-1')

      await expect(apiClient.get('/students', { adapter: failWith(401, { title: 'Unauthorized', status: 401 }) })).rejects.toBeDefined()

      // The logout event clears the user; ProtectedRoute then navigates to /login with { from } (see router.test.tsx).
      expect(logoutListener).toHaveBeenCalledTimes(1)
      expect(assign).not.toHaveBeenCalled()
    })

    it('clears auth storage but does not redirect when already on /login', async () => {
      stubLocation('/login')

      await expect(apiClient.post('/auth/login', {}, { adapter: failWith(401, { title: 'Unauthorized', status: 401 }) })).rejects.toBeDefined()

      expect(logoutListener).toHaveBeenCalledTimes(1)
      expect(assign).not.toHaveBeenCalled()
    })

    it('does not log out or redirect for other error statuses', async () => {
      stubLocation('/students')

      await expect(apiClient.get('/students', { adapter: failWith(403, { title: 'Forbidden', status: 403 }) })).rejects.toBeDefined()

      expect(logoutListener).not.toHaveBeenCalled()
      expect(assign).not.toHaveBeenCalled()
    })
  })

  describe('error normalization', () => {
    beforeEach(() => stubLocation('/collect-fee'))

    it('normalizes ValidationProblemDetails into { problem, validation }', async () => {
      const body = {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { AmountReceived: ['Amount must be greater than zero.'] },
      }

      const error = await apiClient.post('/payments', {}, { adapter: failWith(400, body) }).catch((e) => e)

      expect(error.validation).toEqual(body.errors)
      expect(error.problem).toEqual({ type: body.type, title: body.title, status: 400, detail: undefined })
      expect(error.original).toBeInstanceOf(Error)
      // Validation errors are shown inline by the form, not as a global toast.
      expect(problemListener).not.toHaveBeenCalled()
    })

    it('normalizes ProblemDetails into { problem } and emits an apiProblem event', async () => {
      const body = { type: 'about:blank', title: 'Too Many Requests', status: 429, detail: 'Slow down.' }

      const error = await apiClient.post('/auth/login', {}, { adapter: failWith(429, body) }).catch((e) => e)

      expect(error.problem).toEqual({ type: 'about:blank', title: 'Too Many Requests', status: 429, detail: 'Slow down.' })
      expect(error.validation).toBeUndefined()
      expect(error.original.response.status).toBe(429)
      expect(problemListener).toHaveBeenCalledTimes(1)
      expect((problemListener.mock.calls[0][0] as CustomEvent).detail).toEqual({ kind: 'problem', problem: error.problem })
    })

    it('does not raise the global toast for a 404 ProblemDetails (pages show their own not-found state)', async () => {
      // The API answers 404 for another school's records; ASP.NET status-code pages give it a ProblemDetails body.
      const body = { type: 'https://tools.ietf.org/html/rfc9110#section-15.5.5', title: 'Not Found', status: 404 }

      const error = await apiClient.get('/students/other-school-id', { adapter: failWith(404, body) }).catch((e) => e)

      expect(error.problem).toMatchObject({ title: 'Not Found', status: 404 })
      expect(problemListener).not.toHaveBeenCalled()
    })

    it('wraps other object bodies as problem.detail', async () => {
      const body = { message: 'boom' }

      const error = await apiClient.get('/students', { adapter: failWith(500, body) }).catch((e) => e)

      expect(error.problem).toEqual({ detail: body })
      expect((problemListener.mock.calls[0][0] as CustomEvent).detail.kind).toBe('unknown')
    })

    it('passes through errors without a response body (e.g. network errors)', async () => {
      const error = await apiClient.get('/students', { adapter: failWith() }).catch((e) => e)

      expect(error).toBeInstanceOf(Error)
      expect(error.message).toBe('Network Error')
      expect(error.problem).toBeUndefined()
      expect(problemListener).not.toHaveBeenCalled()
    })
  })
})
