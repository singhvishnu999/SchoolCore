// Single import point used by every page/hook in the app.
// Every call is typed against the generated OpenAPI contract (./schema.d.ts via ./contract): paths, parameters, bodies
// and responses come from the backend's OpenAPI document, so they cannot drift from the real API.

import { apiClient } from './client'
import { callApi, type QueryParams, type RequestBody, type ResponseBody } from './contract'
import type { AuditLogEntry, PagedResult, Student, StudentImportResult } from '@/types'

/** Accepts the paged shape, or a plain array (GET /students without `page`), and always returns a PagedResult. */
export function toPagedResult<T>(data: PagedResult<T> | T[] | null | undefined, page = 1, pageSize = 50): PagedResult<T> {
  if (Array.isArray(data)) return { items: data, total: data.length, page: 1, pageSize: Math.max(data.length, pageSize) }
  if (!data) return { items: [], total: 0, page, pageSize }
  return { items: data.items ?? [], total: data.total ?? 0, page: data.page ?? page, pageSize: data.pageSize ?? pageSize }
}

function toImportResult(data: Partial<StudentImportResult> | null | undefined): StudentImportResult {
  return {
    importedCount: Number(data?.importedCount ?? 0),
    failedCount: Number(data?.failedCount ?? 0),
    errors: (data?.errors ?? []).map(String),
    dryRun: data?.dryRun === true,
  }
}

/** Filters of GET /students (without paging). `schoolId` is only honoured by the backend for SuperAdmin. */
export type StudentListParams = Omit<QueryParams<'/api/students', 'get'>, 'page' | 'pageSize'>

export type StudentCreateInput = RequestBody<'/api/students', 'post'>
export type StudentUpdateInput = RequestBody<'/api/students/{id}', 'put'>
export type SchoolInput = RequestBody<'/api/schools', 'post'>
export type ChargeRuleInput = RequestBody<'/api/charge-rules', 'post'>

export const auth = {
  login: (username: string, password: string) => callApi('post', '/api/auth/login', { body: { username, password } }),
  getCurrentUser: () => callApi('get', '/api/auth/me'),
  logout: () => callApi('post', '/api/auth/logout'),
  changePassword: (currentPassword: string, newPassword: string) =>
    callApi('post', '/api/auth/change-password', { body: { currentPassword, newPassword } }),
}

export const studentsApi = {
  /** Unpaged: GET /students without `page` returns a plain array. */
  list: (params: StudentListParams = {}): Promise<Student[]> =>
    callApi('get', '/api/students', { query: params }).then((data) => (Array.isArray(data) ? data : data.items)),
  /** Paged: GET /students with `page` returns { items, total, page, pageSize }. */
  listPaged: (params: StudentListParams & { page: number; pageSize: number }): Promise<PagedResult<Student>> =>
    callApi('get', '/api/students', { query: params }).then((data) => toPagedResult<Student>(data, params.page, params.pageSize)),
  get: (id: string) => callApi('get', '/api/students/{id}', { path: { id } }),
  feeStatus: (id: string) => callApi('get', '/api/students/{id}/fee-status', { path: { id } }),
  ledger: (id: string) => callApi('get', '/api/students/{id}/ledger', { path: { id } }),
  classes: () => callApi('get', '/api/students/classes'),
  createClass: (input: RequestBody<'/api/students/classes', 'post'>) => callApi('post', '/api/students/classes', { body: input }),
  updateClass: (id: string, input: RequestBody<'/api/students/classes/{id}', 'put'>) =>
    callApi('put', '/api/students/classes/{id}', { path: { id }, body: input }),
  deleteClass: (id: string) => callApi('delete', '/api/students/classes/{id}', { path: { id } }),
  bulkMonthlyTuition: (input: RequestBody<'/api/students/bulk-monthly-tuition', 'post'>) =>
    callApi('post', '/api/students/bulk-monthly-tuition', { body: input }),
  create: (input: StudentCreateInput) => callApi('post', '/api/students', { body: input }),
  /** With dryRun the file is validated and nothing is saved; without it the import is all-or-nothing. */
  import: (file: File, schoolId?: string, options: { dryRun?: boolean } = {}): Promise<StudentImportResult> => {
    const fd = new FormData()
    fd.append('file', file)
    const params: QueryParams<'/api/students/import', 'post'> = { schoolId, ...(options.dryRun ? { dryRun: true } : {}) }
    return apiClient
      .post<ResponseBody<'/api/students/import', 'post'>>('/students/import', fd, { params })
      .then((r) => toImportResult(r.data))
  },
  delete: (id: string) => callApi('delete', '/api/students/{id}', { path: { id } }),
  update: (id: string, input: StudentUpdateInput) => callApi('put', '/api/students/{id}', { path: { id }, body: input }),
  addCharge: (id: string, input: RequestBody<'/api/students/{id}/charges', 'post'>) =>
    callApi('post', '/api/students/{id}/charges', { path: { id }, body: input }),
  updateCharge: (id: string, chargeId: string, input: RequestBody<'/api/students/{id}/charges/{chargeId}', 'put'>) =>
    callApi('put', '/api/students/{id}/charges/{chargeId}', { path: { id, chargeId }, body: input }),
  deleteCharge: (id: string, chargeId: string) =>
    callApi('delete', '/api/students/{id}/charges/{chargeId}', { path: { id, chargeId } }),
  /** Records (as a History entry) that a fee reminder went out; the message itself is sent from the user's phone/printer. */
  recordReminder: (id: string, channel: 'WhatsApp' | 'Letter') =>
    callApi('post', '/api/students/{id}/reminders', { path: { id }, body: { channel } }),
}

export const paymentsApi = {
  create: (input: RequestBody<'/api/payments', 'post'>) => callApi('post', '/api/payments', { body: input }),
  get: (id: string) => callApi('get', '/api/payments/{id}', { path: { id } }),
  receipt: (id: string) => callApi('get', '/api/payments/{id}/receipt', { path: { id } }),
  void: (id: string, reason: string, changedBy: string) =>
    callApi('post', '/api/payments/{id}/void', { path: { id }, body: { reason, changedBy } }),
}

export const dashboardsApi = {
  executive: () => callApi('get', '/api/dashboards/executive'),
  defaulters: () => callApi('get', '/api/dashboards/defaulters'),
  concessions: () => callApi('get', '/api/dashboards/concessions'),
}

/** Accountant reports (one school each: `schoolId` is only sent by a SuperAdmin). Dates are yyyy-MM-dd (IST). */
export const reportsApi = {
  dailyCollection: (query: QueryParams<'/api/reports/daily-collection', 'get'>) =>
    callApi('get', '/api/reports/daily-collection', { query }),
  collectionSummary: (query: QueryParams<'/api/reports/collection-summary', 'get'>) =>
    callApi('get', '/api/reports/collection-summary', { query }),
  classDues: (query: QueryParams<'/api/reports/class-dues', 'get'>) => callApi('get', '/api/reports/class-dues', { query }),
  defaulters: (query: QueryParams<'/api/reports/defaulters', 'get'>) => callApi('get', '/api/reports/defaulters', { query }),
  concessions: (query: QueryParams<'/api/reports/concessions', 'get'>) => callApi('get', '/api/reports/concessions', { query }),
}

export const chargeRulesApi = {
  list: () => callApi('get', '/api/charge-rules'),
  create: (input: ChargeRuleInput) => callApi('post', '/api/charge-rules', { body: input }),
  update: (id: string, input: ChargeRuleInput) => callApi('put', '/api/charge-rules/{id}', { path: { id }, body: input }),
  delete: (id: string) => callApi('delete', '/api/charge-rules/{id}', { path: { id } }),
}

export const chargeTypesApi = {
  list: () => callApi('get', '/api/charge-types'),
  create: (input: RequestBody<'/api/charge-types', 'post'>) => callApi('post', '/api/charge-types', { body: input }),
  delete: (id: string) => callApi('delete', '/api/charge-types/{id}', { path: { id } }),
}

export const transportFeesApi = {
  list: () => callApi('get', '/api/transport-fees'),
  create: (input: RequestBody<'/api/transport-fees', 'post'>) => callApi('post', '/api/transport-fees', { body: input }),
  update: (id: string, input: RequestBody<'/api/transport-fees/{id}', 'put'>) =>
    callApi('put', '/api/transport-fees/{id}', { path: { id }, body: input }),
}

export const feeStructuresApi = {
  list: () => callApi('get', '/api/fee-structures'),
  create: (input: RequestBody<'/api/fee-structures', 'post'>) => callApi('post', '/api/fee-structures', { body: input }),
  update: (id: string, input: RequestBody<'/api/fee-structures/{id}', 'put'>) =>
    callApi('put', '/api/fee-structures/{id}', { path: { id }, body: input }),
  delete: (id: string) => callApi('delete', '/api/fee-structures/{id}', { path: { id } }),
}

export const auditLogApi = {
  list: (params: QueryParams<'/api/audit-log', 'get'> & { page: number; pageSize: number }): Promise<PagedResult<AuditLogEntry>> =>
    callApi('get', '/api/audit-log', { query: params }).then((data) => toPagedResult<AuditLogEntry>(data, params.page, params.pageSize)),
}

export const usersApi = {
  list: () => callApi('get', '/api/users'),
  create: (input: RequestBody<'/api/users', 'post'>) => callApi('post', '/api/users', { body: input }),
  /** SuperAdmin may change role/school/remarks; Admin only remarks of own-school Staff. */
  update: (id: string, input: RequestBody<'/api/users/{id}', 'put'>) => callApi('put', '/api/users/{id}', { path: { id }, body: input }),
  setActive: (id: string, active: boolean) => callApi('post', '/api/users/{id}/active', { path: { id }, body: { active } }),
  delete: (id: string) => callApi('delete', '/api/users/{id}', { path: { id } }),
  resetPassword: (id: string, newPassword: string) =>
    callApi('post', '/api/users/{id}/reset-password', { path: { id }, body: { newPassword } }),
}

export const schoolsApi = {
  list: () => callApi('get', '/api/schools'),
  // receiptPrefix: blank/omitted on create = the school's initials; omitted on update = unchanged (only a SuperAdmin may change it).
  create: (input: SchoolInput) => callApi('post', '/api/schools', { body: input }),
  update: (id: string, input: RequestBody<'/api/schools/{id}', 'put'>) => callApi('put', '/api/schools/{id}', { path: { id }, body: input }),
  delete: (id: string) => callApi('delete', '/api/schools/{id}', { path: { id } }),
}

/** Start new academic year. `schoolId` is required for a SuperAdmin and must be omitted (or their own) for an Admin. */
export const academicYearApi = {
  preview: (schoolId?: string) => callApi('get', '/api/academic-year/rollover/preview', { query: { schoolId } }),
  run: (input: RequestBody<'/api/academic-year/rollover', 'post'>) => callApi('post', '/api/academic-year/rollover', { body: input }),
  history: (schoolId?: string) => callApi('get', '/api/academic-year/rollovers', { query: { schoolId } }),
}

export { apiClient }
