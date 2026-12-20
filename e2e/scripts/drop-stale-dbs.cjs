// Manual cleanup: `npm run drop-stale-dbs` drops every schoolfee_e2e_* database, or only those older than N hours
// with `npm run drop-stale-dbs -- 3`. Do not run it while an e2e run is in progress.
const { dropDatabase, dropStaleDatabases, listE2eDatabases } = require('./db.cjs')

async function main() {
  const hours = process.argv[2] === undefined ? null : Number(process.argv[2])
  if (hours !== null && !Number.isNaN(hours)) {
    console.log((await dropStaleDatabases(hours)).join('\n') || 'nothing to drop')
    return
  }
  const names = await listE2eDatabases()
  for (const name of names) await dropDatabase(name)
  console.log(names.join('\n') || 'nothing to drop')
}

main().catch((error) => {
  console.error(error)
  process.exit(1)
})
