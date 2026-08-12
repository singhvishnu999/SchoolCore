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
      clearAuthStorage()
      if (typeof window !== 'undefined' && window.location.pathname !== '/login') {
        window.location.assign('/login')
      }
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
        normalized.problem = { type: resp.type, title: resp.title, status: resp.status, detail: resp.detail }
        // emit global event for non-validation problem details
        window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'problem', problem: normalized.problem } }))
      } else {
        normalized.problem = { detail: resp }
        window.dispatchEvent(new CustomEvent('apiProblem', { detail: { kind: 'unknown', problem: normalized.problem } }))
      }
      return Promise.reject(normalized)
    }
    return Promise.reject(error)
  },
)
