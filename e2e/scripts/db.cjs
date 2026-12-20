// Throwaway PostgreSQL database helpers for the e2e suite (CommonJS so plain `node` and Playwright can both load it).
//
// The server connection comes from E2E_DB_SERVER (an Npgsql key=value string such as
// "Host=localhost;Port=5432;Username=postgres;Password=postgres"). Locally it falls back to the server and
// credentials of backend/SchoolFeeBackend/appsettings.Development.json, but never to its database: the suite only
// ever creates, uses and drops databases named schoolfee_e2e_*.
const fs = require('node:fs')
const path = require('node:path')
const { Client } = require('pg')

const REPO_ROOT = path.resolve(__dirname, '..', '..')
const DB_PREFIX = 'schoolfee_e2e_'
const DB_NAME_PATTERN = /^schoolfee_e2e_\d{14}_[a-z0-9]{6}$/

/** Parses an Npgsql "Key=Value;Key=Value" connection string into a lower-cased key map. */
function parseNpgsql(connectionString) {
  const map = {}
  for (const part of connectionString.split(';')) {
    const index = part.indexOf('=')
    if (index <= 0) continue
    const key = part.slice(0, index).trim().toLowerCase().replace(/\s+/g, '')
    map[key] = part.slice(index + 1).trim()
  }
  return map
}

function readDevelopmentConnectionString() {
  const file = path.join(REPO_ROOT, 'backend', 'SchoolFeeBackend', 'appsettings.Development.json')
  try {
    const json = JSON.parse(fs.readFileSync(file, 'utf8'))
    return json?.ConnectionStrings?.DefaultConnection ?? null
  } catch {
    return null
  }
}

/** Server connection settings (no database) from E2E_DB_SERVER, else from appsettings.Development.json. */
function serverSettings() {
  const source = process.env.E2E_DB_SERVER || readDevelopmentConnectionString()
  if (!source) {
    throw new Error('Set E2E_DB_SERVER, e.g. "Host=localhost;Port=5432;Username=postgres;Password=postgres".')
  }
  const map = parseNpgsql(source)
  return {
    host: map.host || map.server || 'localhost',
    port: Number(map.port || 5432),
    user: map.username || map.userid || map.user || 'postgres',
    password: map.password || '',
  }
}

/** A new unique database name; the embedded UTC timestamp lets stale databases be recognised later. */
function newDatabaseName() {
  const stamp = new Date().toISOString().replace(/[-:T]/g, '').slice(0, 14)
  const random = Math.random().toString(36).slice(2, 8).padEnd(6, '0')
  return `${DB_PREFIX}${stamp}_${random}`
}

function assertE2eName(name) {
  if (!DB_NAME_PATTERN.test(name)) {
    throw new Error(`Refusing to touch database "${name}": e2e databases must match ${DB_NAME_PATTERN}.`)
  }
}

/** Npgsql connection string for the backend, pointing at the given e2e database. */
function appConnectionString(dbName) {
  assertE2eName(dbName)
  const s = serverSettings()
  return `Host=${s.host};Port=${s.port};Database=${dbName};Username=${s.user};Password=${s.password}`
}

async function withServer(fn) {
  const client = new Client({ ...serverSettings(), database: 'postgres' })
  await client.connect()
  try {
    return await fn(client)
  } finally {
    await client.end()
  }
}

async function createDatabase(dbName) {
  assertE2eName(dbName)
  await withServer((client) => client.query(`CREATE DATABASE "${dbName}"`))
}

async function dropDatabase(dbName) {
  assertE2eName(dbName)
  await withServer((client) => client.query(`DROP DATABASE IF EXISTS "${dbName}" WITH (FORCE)`))
}

async function listE2eDatabases() {
  return withServer(async (client) => {
    const { rows } = await client.query('SELECT datname FROM pg_database WHERE datname LIKE $1 ORDER BY datname', [`${DB_PREFIX}%`])
    return rows.map((r) => r.datname).filter((name) => DB_NAME_PATTERN.test(name))
  })
}

/** Drops e2e databases created more than maxAgeHours ago (left behind by a crashed or killed run). */
async function dropStaleDatabases(maxAgeHours = 3) {
  const cutoff = Date.now() - maxAgeHours * 3600 * 1000
  const dropped = []
  for (const name of await listE2eDatabases()) {
    const m = /_(\d{4})(\d{2})(\d{2})(\d{2})(\d{2})(\d{2})_/.exec(name)
    if (!m) continue
    const created = Date.UTC(+m[1], +m[2] - 1, +m[3], +m[4], +m[5], +m[6])
    if (created < cutoff) {
      await dropDatabase(name)
      dropped.push(name)
    }
  }
  return dropped
}

module.exports = {
  REPO_ROOT,
  appConnectionString,
  createDatabase,
  dropDatabase,
  dropStaleDatabases,
  listE2eDatabases,
  newDatabaseName,
}
