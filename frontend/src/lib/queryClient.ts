import { QueryClient } from '@tanstack/react-query'
import { errorStatus } from '@/lib/errors'

/** Retry once on network/5xx errors; a 4xx (e.g. 404 for another school's record) won't change on retry. */
export function shouldRetryQuery(failureCount: number, error: unknown): boolean {
  const status = errorStatus(error)
  if (status !== undefined && status >= 400 && status < 500) return false
  return failureCount < 1
}

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      refetchOnWindowFocus: false,
      retry: shouldRetryQuery,
    },
  },
})
