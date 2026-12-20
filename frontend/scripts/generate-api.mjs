#!/usr/bin/env node
// Regenerates the API contract from the backend:
//   1. builds backend/SchoolFeeBackend with build-time OpenAPI generation (Microsoft.Extensions.ApiDescription.Server,
//      which Swashbuckle already references). The app is started in-process only to read endpoint metadata: no database
//      and no running server are needed (Program.cs skips migrations/seeding under the generator).
//   2. writes the document to frontend/openapi.json (pretty-printed, LF, so the output is byte-for-byte reproducible).
//   3. generates TypeScript types from it with openapi-typescript into src/api/schema.d.ts.
//
// Usage (from frontend/): npm run generate:api            -> steps 1-3
//                         npm run generate:api -- --types-only   -> step 3 only (no .NET SDK needed)
// CI runs it and fails when openapi.json or src/api/schema.d.ts differ from what is committed.
import { execFileSync } from 'node:child_process'
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import openapiTS, { astToString } from 'openapi-typescript'

const frontendDir = resolve(dirname(fileURLToPath(import.meta.url)), '..')
const projectDir = resolve(frontendDir, '../backend/SchoolFeeBackend')
const specPath = join(frontendDir, 'openapi.json')
const typesPath = join(frontendDir, 'src/api/schema.d.ts')

if (!process.argv.includes('--types-only')) {
  const outDir = mkdtempSync(join(tmpdir(), 'schoolcore-openapi-'))
  try {
    // The generator target is incremental on the built dll; drop its marker so the document is always written to outDir.
    rmSync(join(projectDir, 'obj/SchoolFeeBackend.OpenApiFiles.cache'), { force: true })
    execFileSync(
      'dotnet',
      [
        'build',
        join(projectDir, 'SchoolFeeBackend.csproj'),
        '--configuration',
        'Release',
        '-p:OpenApiGenerateDocumentsOnBuild=true',
        `-p:OpenApiDocumentsDirectory=${outDir}`,
      ],
      // Development: appsettings.Development.json supplies the (unused) connection string and the JWT key Program.cs requires.
      { stdio: 'inherit', env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Development' } },
    )
    const generated = join(outDir, 'SchoolFeeBackend.json')
    if (!existsSync(generated)) throw new Error(`The backend build did not write ${generated}`)
    const document = JSON.parse(readFileSync(generated, 'utf8'))
    writeFileSync(specPath, `${JSON.stringify(document, null, 2)}\n`)
    console.log(`Wrote ${specPath}`)
  } finally {
    rmSync(outDir, { recursive: true, force: true })
  }
}

const ast = await openapiTS(JSON.parse(readFileSync(specPath, 'utf8')))
const header = [
  '// GENERATED FILE - do not edit. Source: frontend/openapi.json (from the backend).',
  '// Regenerate with `npm run generate:api` (see frontend/README.md).',
  '',
].join('\n')
writeFileSync(typesPath, `${header}\n${astToString(ast)}`)
console.log(`Wrote ${typesPath}`)
