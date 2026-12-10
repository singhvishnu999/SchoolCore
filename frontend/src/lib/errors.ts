/**
 * Best human-readable message from an API error.
 *
 * Understands the shape produced by the apiClient interceptor:
 *   { problem: { type, title, status, detail }, validation?: { field: [msg] }, original }
 * where `problem.detail` is a string for ProblemDetails, or the raw body (e.g. 409 `{ message }`)
 * for non-ProblemDetails responses. Also copes with raw axios errors and plain Errors.
 *
 * Priority: problem.detail -> validation messages joined -> `{ message }` body -> title -> Error.message -> fallback.
 */
export function getErrorMessage(error: unknown, fallback = 'Something went wrong. Please try again.'): string {
  if (error == null) return fallback
  if (typeof error === 'string') return error.trim() || fallback

  const err = error as any
  const rawBody = err?.response?.data ?? err?.original?.response?.data
  const problem = err?.problem ?? (rawBody && typeof rawBody === 'object' ? rawBody : undefined)
  const detail = problem?.detail

  if (typeof detail === 'string' && detail.trim()) return detail.trim()

  const validation = err?.validation ?? (rawBody && typeof rawBody === 'object' ? rawBody.errors : undefined)
  const validationMessages = flattenValidation(validation)
  if (validationMessages.length) return validationMessages.join(' ')

  const bodyMessage = messageOf(detail) ?? messageOf(rawBody) ?? (typeof rawBody === 'string' ? rawBody : undefined)
  if (bodyMessage) return bodyMessage

  if (typeof problem?.title === 'string' && problem.title.trim()) return problem.title.trim()
  if (error instanceof Error && error.message) return error.message
  if (typeof err?.message === 'string' && err.message.trim()) return err.message.trim()
  return fallback
}

function messageOf(value: unknown): string | undefined {
  if (!value || typeof value !== 'object') return undefined
  // `{ message }` (409 business rules) or `{ error }` (the API's 500 handler and import upload errors).
  const { message, error } = value as { message?: unknown; error?: unknown }
  if (typeof message === 'string' && message.trim()) return message.trim()
  return typeof error === 'string' && error.trim() ? error.trim() : undefined
}

function flattenValidation(validation: unknown): string[] {
  if (!validation || typeof validation !== 'object') return []
  const messages: string[] = []
  for (const value of Object.values(validation as Record<string, unknown>)) {
    if (Array.isArray(value)) messages.push(...value.map(String).filter((m) => m.trim()))
    else if (typeof value === 'string' && value.trim()) messages.push(value)
  }
  return messages
}

/** HTTP status of an API error (normalized by the apiClient interceptor, or a raw axios error). */
export function errorStatus(error: unknown): number | undefined {
  const err = error as any
  const status = err?.problem?.status ?? err?.original?.response?.status ?? err?.response?.status
  return typeof status === 'number' ? status : undefined
}

/**
 * True for a 404. The API answers 404 for records of another school as well as for missing ones,
 * so pages show their normal "not found" state for it.
 */
export function isNotFoundError(error: unknown): boolean {
  return errorStatus(error) === 404
}
