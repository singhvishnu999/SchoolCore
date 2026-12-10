// Drops this run's throwaway database. Runs before Playwright stops the webServers, hence WITH (FORCE).
const { dropDatabase } = require('./scripts/db.cjs')

module.exports = async function globalTeardown() {
  const dbName = process.env.E2E_DB_NAME
  if (!dbName) return
  await dropDatabase(dbName)
  console.log(`[e2e] dropped database ${dbName}`)
}
