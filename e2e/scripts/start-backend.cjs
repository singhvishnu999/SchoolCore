// Playwright webServer command for the API.
//
// Playwright starts webServers BEFORE globalSetup, so this script (not globalSetup) prepares everything the API needs:
//   1. builds backend/SchoolFeeBackend into e2e/.backend-build (holding backend/.buildlock while building, so it never
//      races another build of the same project; the running copy lives outside bin/, so it never blocks later builds),
//   2. creates the throwaway database E2E_DB_NAME (schoolfee_e2e_*),
//   3. runs the built API in Development (migrations + demo seed) against that database.
// The database is dropped by global-teardown.cjs, or here if the API exits on its own.
//
// Env: E2E_DB_NAME (set by playwright.config.ts), E2E_API_PORT, E2E_WEB_PORT, E2E_DB_SERVER,
//      E2E_BACKEND_DLL (optional: run this prebuilt SchoolFeeBackend.dll instead of building).
const fs = require('node:fs')
const path = require('node:path')
const { spawn, spawnSync } = require('node:child_process')
const { REPO_ROOT, appConnectionString, createDatabase, dropDatabase, dropStaleDatabases } = require('./db.cjs')

const dbName = process.env.E2E_DB_NAME
const apiPort = process.env.E2E_API_PORT || '5055'
const webPort = process.env.E2E_WEB_PORT || '5174'
const project = path.join(REPO_ROOT, 'backend', 'SchoolFeeBackend', 'SchoolFeeBackend.csproj')
const outDir = path.join(REPO_ROOT, 'e2e', '.backend-build')
const lockDir = path.join(REPO_ROOT, 'backend', '.buildlock')

const LOCK_RETRY_MS = 20_000
const LOCK_TIMEOUT_MS = 15 * 60_000
const BUILD_ATTEMPTS = 6
const BUILD_RETRY_MS = 30_000

const log = (message) => console.log(`[e2e backend] ${message}`)
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms))

let holdingLock = false
function releaseLock() {
  if (!holdingLock) return
  holdingLock = false
  try {
    fs.rmdirSync(lockDir)
  } catch (error) {
    log(`could not remove ${lockDir}: ${error.message}`)
  }
}
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) {
  process.on(signal, () => {
    releaseLock()
    process.exit(130)
  })
}
process.on('exit', releaseLock)

async function acquireLock() {
  const deadline = Date.now() + LOCK_TIMEOUT_MS
  for (;;) {
    try {
      fs.mkdirSync(lockDir) // atomic: fails with EEXIST while someone else is building
      holdingLock = true
      return
    } catch (error) {
      if (error.code !== 'EEXIST') throw error
      if (Date.now() > deadline) throw new Error(`Timed out waiting for the build lock ${lockDir}`)
      log(`build lock is held by someone else; retrying in ${LOCK_RETRY_MS / 1000}s`)
      await sleep(LOCK_RETRY_MS)
    }
  }
}

async function buildBackend() {
  for (let attempt = 1; attempt <= BUILD_ATTEMPTS; attempt++) {
    await acquireLock()
    let status
    try {
      log(`building ${path.relative(REPO_ROOT, project)} (attempt ${attempt}/${BUILD_ATTEMPTS})`)
      const result = spawnSync('dotnet', ['build', project, '-c', 'Debug', '-o', outDir, '--nologo', '-v', 'q', '-clp:ErrorsOnly'], {
        stdio: 'inherit',
        env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: '1', DOTNET_NOLOGO: '1' },
      })
      status = result.status
    } finally {
      releaseLock()
    }
    if (status === 0) return path.join(outDir, 'SchoolFeeBackend.dll')
    // The backend may be mid-edit by someone else: wait and try again.
    if (attempt < BUILD_ATTEMPTS) {
      log(`build failed (exit ${status}); retrying in ${BUILD_RETRY_MS / 1000}s`)
      await sleep(BUILD_RETRY_MS)
    }
  }
  throw new Error('The backend did not build.')
}

async function main() {
  if (!dbName) throw new Error('E2E_DB_NAME is not set (it is set by playwright.config.ts).')

  try {
    const stale = await dropStaleDatabases()
    if (stale.length) log(`dropped stale databases: ${stale.join(', ')}`)
  } catch (error) {
    log(`could not check for stale databases: ${error.message}`)
  }

  const dll = process.env.E2E_BACKEND_DLL ? path.resolve(process.env.E2E_BACKEND_DLL) : await buildBackend()

  await createDatabase(dbName)
  log(`created database ${dbName}; starting API on http://localhost:${apiPort}`)

  const child = spawn('dotnet', [dll], {
    cwd: path.dirname(dll), // content root: appsettings*.json next to the dll
    stdio: 'inherit',
    env: {
      ...process.env,
      ASPNETCORE_ENVIRONMENT: 'Development',
      DOTNET_ENVIRONMENT: 'Development',
      ASPNETCORE_URLS: `http://localhost:${apiPort}`,
      ConnectionStrings__DefaultConnection: appConnectionString(dbName),
      Cors__AllowedOrigins__0: `http://localhost:${webPort}`,
    },
  })

  child.on('exit', async (code, signal) => {
    log(`API exited (${signal ?? code}); dropping ${dbName}`)
    try {
      await dropDatabase(dbName)
    } catch (error) {
      log(`could not drop ${dbName}: ${error.message}`)
    }
    process.exit(code ?? 1)
  })
}

main().catch((error) => {
  console.error(`[e2e backend] ${error.stack || error.message}`)
  releaseLock()
  process.exit(1)
})
