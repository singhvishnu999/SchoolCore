import { describe, expect, it } from 'vitest'
import { errorStatus, getErrorMessage, isNotFoundError } from './errors'

describe('getErrorMessage', () => {
  it('prefers ProblemDetails detail', () => {
    expect(getErrorMessage({ problem: { title: 'Bad Request', status: 400, detail: 'Amount must be positive.' } })).toBe('Amount must be positive.')
  })

  it('joins validation messages from every field', () => {
    const err = {
      problem: { title: 'One or more validation errors occurred.', status: 400 },
      validation: { NewPassword: ['Too short.', 'Needs a digit.'], CurrentPassword: ['Incorrect.'] },
    }
    expect(getErrorMessage(err)).toBe('Too short. Needs a digit. Incorrect.')
  })

  it('reads a 409 { message } body (wrapped as problem.detail by the API client)', () => {
    expect(getErrorMessage({ problem: { detail: { message: 'Charge type is in use.' } } })).toBe('Charge type is in use.')
  })

  it('reads { message } and ValidationProblem bodies from a raw axios error', () => {
    expect(getErrorMessage({ response: { status: 409, data: { message: 'School has payments.' } } })).toBe('School has payments.')
    expect(getErrorMessage({ response: { status: 400, data: { title: 'x', errors: { '': ['You cannot disable yourself.'] } } } })).toBe('You cannot disable yourself.')
  })

  it("reads the API's { error } bodies (500 handler, missing import file) wrapped as problem.detail", () => {
    expect(getErrorMessage({ problem: { detail: { error: 'The operation could not be completed.' } } })).toBe('The operation could not be completed.')
    expect(getErrorMessage({ response: { status: 400, data: { error: 'File is required.' } } })).toBe('File is required.')
  })

  it('falls back to the ProblemDetails title', () => {
    expect(getErrorMessage({ problem: { title: 'Forbidden', status: 403 } })).toBe('Forbidden')
  })

  it('uses Error.message for plain errors (e.g. network errors)', () => {
    expect(getErrorMessage(new Error('Network Error'))).toBe('Network Error')
  })

  it('returns the fallback when nothing useful is present', () => {
    expect(getErrorMessage(undefined, 'Nope.')).toBe('Nope.')
    expect(getErrorMessage({ problem: { detail: {} } }, 'Nope.')).toBe('Nope.')
    expect(getErrorMessage({ validation: { a: [] } }, 'Nope.')).toBe('Nope.')
    expect(getErrorMessage({})).toBe('Something went wrong. Please try again.')
  })

  it('never returns an object', () => {
    expect(typeof getErrorMessage({ problem: { detail: { nested: { message: 1 } } } })).toBe('string')
  })
})

describe('isNotFoundError', () => {
  it('recognises 404 in the normalized and raw axios shapes', () => {
    expect(isNotFoundError({ problem: { status: 404 } })).toBe(true)
    expect(isNotFoundError({ original: { response: { status: 404 } } })).toBe(true)
    expect(isNotFoundError({ response: { status: 404 } })).toBe(true)
    expect(isNotFoundError({ problem: { status: 500 } })).toBe(false)
    expect(isNotFoundError(new Error('Network Error'))).toBe(false)
    expect(isNotFoundError(undefined)).toBe(false)
    expect(errorStatus({ problem: { status: 409 } })).toBe(409)
  })
})
