import axios from 'axios'
import { clearAuthStorage } from '@/lib/authStorage'

export const apiClient = axios.create({
  baseURL: import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5000/api',
  withCredentials: true,
})

apiClient.interceptors.request.use((config) => config)

apiClient.interceptors.response.use(
  (response) => response,
  (error) => {
    if (error.response?.status === 401) {
      // Signs the app out (AuthProvider clears the user and the cache); ProtectedRoute then sends the user to /login
      // remembering the current page. A full-page redirect here would lose that page (and any form in progress).
      clearAuthStorage()
    }
    // Normalize ProblemDetails / validation responses into a consistent shape
    const resp = error.response?.data
    if (resp && typeof resp === 'object') {
      const normalized: any = { original: error }
      if (resp.errors) {
        // ValidationProblem: { type,title,status,errors:{ field: [msg] } }
        normalized.validation = resp.errors
        normalized.problem = { type: resp.type, title: resp.title, status: resp.status, detail: resp.detail }
      } else if (resp.type || resp.title) {
        normalized.problem = { type: resp.type, title: resp.title, status: resp.status ?? error.response?.status, detail: resp.detail }
        // Emit a global event for non-validation problem details. Not for a 404: the API also answers 404 for
        // another school's records, and the page shows its own "not found" state for it.
        if (error.response?.status !== 404) {
          window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'problem', problem: normalized.problem } }))
        }
      } else if (typeof resp.message === 'string' && (error.response?.status ?? 0) < 500) {
        // 4xx business-rule responses such as 409 { message }: pages show these inline, so no global toast.
        normalized.problem = { status: error.response?.status, detail: resp.message }
      } else {
        normalized.problem = { detail: resp }
        window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'unknown', problem: normalized.problem } }))
      }
      return Promise.reject(normalized)
    }
    return Promise.reject(error)
  },
)
