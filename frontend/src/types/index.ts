// Domain types used by the pages. They are aliases of the generated OpenAPI types (src/api/schema.d.ts, produced from the
// backend by `npm run generate:api`), so they cannot drift from what the API really sends: a backend DTO change shows up
// here as a type error. Do not add hand-written fields; change the backend DTO and regenerate instead.

import type { Schemas } from '@/api/contract'

/** "SuperAdmin" | "Admin" | "Staff" (validated by the backend). */
export type Role = Schemas['UserDto']['role']

export type School = Schemas['SchoolDto']

/** The signed-in user (GET /api/auth/me, POST /api/auth/login). */
export type AuthUser = Schemas['AuthUserDto']

/** Shape of every paged list endpoint: { items, total, page, pageSize } (checked against the generated types below). */
export interface PagedResult<T> {
  items: T[]
  total: number
  page: number
  pageSize: number
}

/** POST /students/import result (dry run or real). */
export type StudentImportResult = Schemas['ImportResult']

export type ClassRoom = Schemas['ClassRoom']

export type Student = Schemas['StudentDto']

export type TransportFee = Schemas['TransportFeeDto']

export type FeeStructure = Schemas['FeeStructureDto']

export type FeeStatus = Schemas['FeeStatusDto']

/** Charge types are created by a SuperAdmin (POST /charge-types), so the name is free text. */
export type ChargeTypeName = Schemas['ChargeTypeDto']['name']

export type ChargeType = Schemas['ChargeTypeDto']

export type ChargeRule = Schemas['ChargeRuleDto']

export type StudentCharge = Schemas['StudentChargeDto']

/** Free text for the API (the UI offers Cash / UPI / Cheque / Bank Transfer). */
export type PaymentMode = Schemas['PaymentDto']['mode']

export type PaymentAllocation = Schemas['PaymentAllocationDto']

export type Payment = Schemas['PaymentDto']

/** GET /payments/{id}/receipt: what a printed receipt shows. */
export type Receipt = Schemas['ReceiptDto']

export type AuditLogEntry = Schemas['AuditLogEntryDto']

export type AppUser = Schemas['UserDto']

/** Body of PUT /api/users/{id}. schoolId must be null for SuperAdmin and set for Admin/Staff. */
export type UpdateUserInput = Schemas['UserUpdateRequest']

export type ExecutiveDashboardData = Schemas['ExecutiveDashboardDto']

export type DefaulterRow = Schemas['DefaulterDto']

export type ConcessionRow = Schemas['ConcessionDto']

// Reports (GET /api/reports/*)
export type ReportSchool = Schemas['ReportSchoolDto']
export type ReportTotal = Schemas['ReportTotalDto']
export type DailyCollectionReport = Schemas['DailyCollectionReportDto']
export type DailyCollectionReceipt = Schemas['DailyCollectionReceiptDto']
export type CollectionSummaryReport = Schemas['CollectionSummaryReportDto']
export type CollectionSummaryRow = Schemas['CollectionSummaryRowDto']
export type ClassDuesReport = Schemas['ClassDuesReportDto']
export type ClassDuesRow = Schemas['ClassDuesRowDto']
export type DefaulterReport = Schemas['DefaulterReportDto']
export type DefaulterReportRow = Schemas['DefaulterReportRowDto']
export type ConcessionReport = Schemas['ConcessionReportDto']
export type ConcessionReportRow = Schemas['ConcessionReportRowDto']

// Compile-time check that the generic PagedResult matches what the API sends for each paged endpoint.
type Equals<A, B> = (<T>() => T extends A ? 1 : 2) extends <T>() => T extends B ? 1 : 2 ? true : false
type Assert<T extends true> = T
export type PagedResultContractCheck = [
  Assert<Equals<Schemas['StudentDtoPagedResult'], PagedResult<Student>>>,
  Assert<Equals<Schemas['AuditLogEntryDtoPagedResult'], PagedResult<AuditLogEntry>>>,
]
