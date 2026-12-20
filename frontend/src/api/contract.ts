// Typed access to the backend API, driven by the generated OpenAPI types in ./schema.d.ts (`npm run generate:api`).
// Requests still go through the shared axios client (cookie auth, 401 sign-out, problem-details normalization).

import type { AxiosRequestConfig } from 'axios'
import { apiClient } from './client'
import type { components, paths } from './schema'

/** Every schema of the OpenAPI document, e.g. `Schemas['StudentDto']`. */
export type Schemas = components['schemas']

export type ApiPath = keyof paths
export type HttpMethod = 'get' | 'post' | 'put' | 'delete'

type Operation<P extends ApiPath, M extends HttpMethod> = NonNullable<paths[P][M]>

/** Paths that support method M. */
export type PathsWith<M extends HttpMethod> = {
  [P in ApiPath]: [NonNullable<paths[P][M]>] extends [never] ? never : P
}[ApiPath]

type JsonContent<T> = T extends { content: { 'application/json': infer B } } ? B : undefined
type SuccessStatus = 200 | 201 | 204

/** JSON body of the operation's success response (undefined for 204 No Content). */
export type ResponseBody<P extends ApiPath, M extends HttpMethod> =
  Operation<P, M> extends { responses: infer R } ? JsonContent<R[keyof R & SuccessStatus]> : never

/** JSON request body of the operation (never when it takes none). */
export type RequestBody<P extends ApiPath, M extends HttpMethod> =
  Operation<P, M> extends { requestBody: { content: { 'application/json': infer B } } } ? B : never

/** Query parameters of the operation (never when it takes none). */
export type QueryParams<P extends ApiPath, M extends HttpMethod> =
  Operation<P, M> extends { parameters: { query?: infer Q } } ? NonNullable<Q> : never

type PathParams<P extends ApiPath, M extends HttpMethod> =
  Operation<P, M> extends { parameters: { path: infer X } } ? X : never

export type RequestOptions<P extends ApiPath, M extends HttpMethod> =
  ([PathParams<P, M>] extends [never] ? { path?: undefined } : { path: PathParams<P, M> }) &
  ([QueryParams<P, M>] extends [never] ? { query?: undefined } : { query?: QueryParams<P, M> }) &
  ([RequestBody<P, M>] extends [never] ? { body?: undefined } : { body: RequestBody<P, M> })

/** "/api/students/{id}" + { id: "s1" } -> "/students/s1" (the client's baseURL already ends with /api). */
export function toUrl(path: string, params?: Record<string, string | number>): string {
  return path.replace(/^\/api(?=\/)/, '').replace(/\{(\w+)\}/g, (_, name: string) => {
    const value = params?.[name]
    if (value === undefined) throw new Error(`Missing path parameter "${name}" for ${path}`)
    return encodeURIComponent(String(value))
  })
}

/**
 * Calls an API operation: the path, method, path/query parameters, body and response type are all checked against the
 * OpenAPI document. Errors are rejected exactly as by `apiClient` (see client.ts).
 */
export function callApi<M extends HttpMethod, P extends PathsWith<M>>(
  method: M,
  path: P,
  ...[options, config]: {} extends RequestOptions<P, M>
    ? [options?: RequestOptions<P, M>, config?: AxiosRequestConfig]
    : [options: RequestOptions<P, M>, config?: AxiosRequestConfig]
): Promise<ResponseBody<P, M>> {
  const opts = (options ?? {}) as { path?: Record<string, string | number>; query?: object; body?: unknown }
  return apiClient
    .request<ResponseBody<P, M>>({
      ...config,
      method,
      url: toUrl(path, opts.path),
      ...(opts.query !== undefined ? { params: opts.query } : {}),
      ...(opts.body !== undefined ? { data: opts.body } : {}),
    })
    .then((r) => r.data)
}
