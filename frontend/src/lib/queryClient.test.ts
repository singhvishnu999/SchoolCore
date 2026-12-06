import { describe, expect, it } from 'vitest'
import { shouldRetryQuery } from './queryClient'

describe('shouldRetryQuery', () => {
  it('does not retry a 4xx (e.g. 404 for another school record)', () => {
    expect(shouldRetryQuery(0, { problem: { status: 404 } })).toBe(false)
    expect(shouldRetryQuery(0, { original: { response: { status: 403 } } })).toBe(false)
    expect(shouldRetryQuery(0, { response: { status: 400 } })).toBe(false)
  })

  it('retries network / 5xx errors once', () => {
    expect(shouldRetryQuery(0, new Error('Network Error'))).toBe(true)
    expect(shouldRetryQuery(0, { problem: { status: 500 } })).toBe(true)
    expect(shouldRetryQuery(1, { problem: { status: 500 } })).toBe(false)
  })
})
