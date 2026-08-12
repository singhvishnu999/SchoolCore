// Single import point used by every page/hook in the app.
// This frontend now talks exclusively to the real backend API.

import { apiClient } from './client'

export const auth = {
  login: (username: string, password: string) => apiClient.post('/auth/login', { username, password }).then((r) => r.data),
  getCurrentUser: () => apiClient.get('/auth/me').then((r) => r.data),
  logout: () => apiClient.post('/auth/logout').then((r) => r.data),

  // Forgot/reset password
  forgotPassword: (username: string) => apiClient.post('/auth/forgot-password', { username }).then((r) => r.data),
  resetPassword: (input: { token: string; newPassword: string }) => apiClient.post('/auth/reset-password', input).then((r) => r.data),
}

export const studentsApi = {
  list: (params: { classId?: string; status?: string; search?: string; schoolId?: string } = {}) => apiClient.get('/students', { params }).then((r) => r.data),
  get: (id: string) => apiClient.get(`/students/${id}`).then((r) => r.data),
  feeStatus: (id: string) => apiClient.get(`/students/${id}/fee-status`).then((r) => r.data),
  ledger: (id: string) => apiClient.get(`/students/${id}/ledger`).then((r) => r.data),
  classes: () => apiClient.get('/students/classes').then((r) => r.data),
  createClass: (input: { name: string; sortOrder: number; schoolId?: string }) => apiClient.post('/students/classes', input).then((r) => r.data),
  updateClass: (id: string, input: { name: string; sortOrder: number }) => apiClient.put(`/students/classes/${id}`, input).then((r) => r.data),
  deleteClass: (id: string) => apiClient.delete(`/students/classes/${id}`).then((r) => r.data),
  bulkMonthlyTuition: (input: { classId?: string; academicYear: string; monthIndex: number; schoolId?: string }) =>
    apiClient.post('/students/bulk-monthly-tuition', input).then((r) => r.data),
  create: (input: {
    admissionNo: number
    name: string
    classId: string
    className: string
    transportOpted: boolean
    transportArea?: string
    admissionFee?: number
    previousSchool?: string
    tcNumber?: string
    birthCertificateSubmitted: boolean
    aadhaarSubmitted: boolean
    remarks?: string
    dob?: string
    fatherName?: string
    motherName?: string
    gender?: string
    address?: string
    village?: string
    contactNo?: string
    admissionDate?: string
    status: string
    schoolId?: string
  }) => apiClient.post('/students', input).then((r) => r.data),
  import: (file: File, schoolId?: string) => {
    const fd = new FormData()
    fd.append('file', file)
    return apiClient.post('/students/import', fd, { params: { schoolId } }).then((r) => r.data)
  },
  delete: (id: string) => apiClient.delete(`/students/${id}`).then((r) => r.data),
  update: (id: string, input: {
    admissionNo: number
    name: string
    classId: string
    className: string
    transportOpted: boolean
    transportArea?: string
    admissionFee?: number
    previousSchool?: string
    tcNumber?: string
    birthCertificateSubmitted: boolean
    aadhaarSubmitted: boolean
    remarks?: string
    dob?: string
    fatherName?: string
    motherName?: string
    gender?: string
    address?: string
    village?: string
    contactNo?: string
    admissionDate?: string
    status: string
  }) => apiClient.put(`/students/${id}`, input).then((r) => r.data),
  addCharge: (id: string, input: { chargeTypeId: string; chargeTypeName: string; description?: string; date?: string; remarks?: string; amount: number; dueDate: string; academicYear?: string }) =>
    apiClient.post(`/students/${id}/charges`, input).then((r) => r.data),
  updateCharge: (id: string, chargeId: string, input: { description?: string; date?: string; remarks?: string; amount: number; dueDate: string }) =>
    apiClient.put(`/students/${id}/charges/${chargeId}`, input).then((r) => r.data),
  deleteCharge: (id: string, chargeId: string) => apiClient.delete(`/students/${id}/charges/${chargeId}`).then((r) => r.data),
}

export const paymentsApi = {
  create: (input: {
    studentId: string
    amountReceived: number
    concessionGiven: number
    mode: string
    remarks?: string
    receivedBy: string
  }) => apiClient.post('/payments', input).then((r) => r.data),
  get: (id: string) => apiClient.get(`/payments/${id}`).then((r) => r.data),
  void: (id: string, reason: string, changedBy: string) => apiClient.post(`/payments/${id}/void`, { reason, changedBy }).then((r) => r.data),
}

export const dashboardsApi = {
  executive: () => apiClient.get('/dashboards/executive').then((r) => r.data),
  defaulters: () => apiClient.get('/dashboards/defaulters').then((r) => r.data),
  concessions: () => apiClient.get('/dashboards/concessions').then((r) => r.data),
}

export const chargeRulesApi = {
  list: () => apiClient.get('/charge-rules').then((r) => r.data),
  create: (input: {
    schoolId?: string
    classId: string | null
    className: string
    chargeTypeId: string
    chargeTypeName: string
    monthIndex: number
    amount: number
    mandatory: boolean
    remarks?: string
    academicYear: string
  }) => apiClient.post('/charge-rules', input).then((r) => r.data),
  update: (id: string, input: {
    schoolId?: string
    classId: string | null
    className: string
    chargeTypeId: string
    chargeTypeName: string
    monthIndex: number
    amount: number
    mandatory: boolean
    remarks?: string
    academicYear: string
  }) => apiClient.put(`/charge-rules/${id}`, input).then((r) => r.data),
  delete: (id: string) => apiClient.delete(`/charge-rules/${id}`).then((r) => r.data),
}

export const chargeTypesApi = {
  list: () => apiClient.get('/charge-types').then((r) => r.data),
  create: (input: { name: string; isRecurringMonthly: boolean }) => apiClient.post('/charge-types', input).then((r) => r.data),
  delete: (id: string) => apiClient.delete(`/charge-types/${id}`).then((r) => r.data),
}

export const transportFeesApi = {
  list: () => apiClient.get('/transport-fees').then((r) => r.data),
  create: (input: { area: string; monthlyFee: number; notes?: string; schoolId?: string }) => apiClient.post('/transport-fees', input).then((r) => r.data),
}

export const feeStructuresApi = {
  list: () => apiClient.get('/fee-structures').then((r) => r.data),
  create: (input: { classId: string; className: string; monthlyTuitionFee: number; notes?: string; schoolId?: string }) =>
    apiClient.post('/fee-structures', input).then((r) => r.data),
  update: (id: string, input: { classId: string; className: string; monthlyTuitionFee: number; notes?: string }) =>
    apiClient.put(`/fee-structures/${id}`, input).then((r) => r.data),
  delete: (id: string) => apiClient.delete(`/fee-structures/${id}`).then((r) => r.data),
}

export const auditLogApi = {
  list: () => apiClient.get('/audit-log').then((r) => r.data),
}

export const usersApi = {
  list: () => apiClient.get('/users').then((r) => r.data),
  create: (input: { username: string; role: string; schoolId: string | null; password?: string; remarks?: string }) => apiClient.post('/users', input).then((r) => r.data),
  setActive: (id: string, active: boolean) => apiClient.post(`/users/${id}/active`, { active }).then((r) => r.data),
  delete: (id: string) => apiClient.delete(`/users/${id}`).then((r) => r.data),

}

export const schoolsApi = {
  list: () => apiClient.get('/schools').then((r) => r.data),
  create: (input: { name: string; address?: string; directorName?: string; directorPhone?: string; principalName?: string; principalPhone?: string; location?: string; email?: string; academicYearStartMonth: number; currentAcademicYear: string; status: 'Active' | 'Suspended' }) =>
    apiClient.post('/schools', input).then((r) => r.data),
  update: (id: string, input: { name: string; address?: string; directorName?: string; directorPhone?: string; principalName?: string; principalPhone?: string; location?: string; email?: string; academicYearStartMonth: number; currentAcademicYear: string; status: 'Active' | 'Suspended' }) =>
    apiClient.put(`/schools/${id}`, input).then((r) => r.data),
  delete: (id: string) => apiClient.delete(`/schools/${id}`).then((r) => r.data),
}

export { apiClient }
