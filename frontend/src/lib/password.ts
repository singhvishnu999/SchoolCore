import { z } from 'zod'

/** Mirrors the backend password policy: 8+ characters with upper-case, lower-case and a digit. */
export const PASSWORD_RULES_HINT = 'At least 8 characters, with an uppercase letter, a lowercase letter and a number.'

export const passwordSchema = z
  .string()
  .min(8, 'Password must be at least 8 characters.')
  .regex(/[A-Z]/, 'Password must contain an uppercase letter.')
  .regex(/[a-z]/, 'Password must contain a lowercase letter.')
  .regex(/\d/, 'Password must contain a number.')

/** First rule the password breaks, or null when it is acceptable. */
export function passwordProblem(password: string): string | null {
  const result = passwordSchema.safeParse(password)
  return result.success ? null : result.error.issues[0]?.message ?? 'Invalid password.'
}
