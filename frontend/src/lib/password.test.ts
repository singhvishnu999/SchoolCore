import { describe, expect, it } from 'vitest'
import { passwordProblem } from './password'

describe('passwordProblem', () => {
  it.each([
    ['Short1A', 'at least 8 characters'],
    ['alllower1', 'uppercase'],
    ['ALLUPPER1', 'lowercase'],
    ['NoDigitsHere', 'number'],
  ])('rejects %s (%s)', (password, rule) => {
    expect(passwordProblem(password)).toMatch(new RegExp(rule))
  })

  it('accepts a password meeting every rule', () => {
    expect(passwordProblem('Secret123')).toBeNull()
  })
})
