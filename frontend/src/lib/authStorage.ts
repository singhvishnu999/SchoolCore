export const LOGOUT_EVENT = 'rohtas_erp_logout'

export function getStoredAuth() {
  return null
}

export function getStoredToken() {
  return null
}

export function setAuthStorage(_token: string, _user: unknown) {
  // Auth is now managed through HttpOnly cookies and in-memory app state.
}

export function clearAuthStorage() {
  if (typeof window === 'undefined') return

  window.dispatchEvent(new Event(LOGOUT_EVENT))
}
