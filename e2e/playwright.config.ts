import { defineConfig, devices } from '@playwright/test'

// eslint-disable-next-line @typescript-eslint/no-require-imports
const { newDatabaseName } = require('./scripts/db.cjs') as { newDatabaseName: () => string }

// One throwaway database per run. The config is evaluated in the runner and again in every worker; setting the env var
// here (once, in the runner) makes the workers and the webServer inherit the same name.
process.env.E2E_DB_NAME ||= newDatabaseName()

const apiPort = process.env.E2E_API_PORT || '5055'
const webPort = process.env.E2E_WEB_PORT || '5174'
process.env.E2E_API_PORT = apiPort
process.env.E2E_WEB_PORT = webPort

const WEB_URL = `http://localhost:${webPort}`
const isCI = !!process.env.CI

export default defineConfig({
  testDir: './tests',
  fullyParallel: true,
  forbidOnly: isCI,
  retries: isCI ? 1 : 0,
  workers: 2,
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: [['list'], ['html', { open: 'never' }]],
  globalTeardown: './global-teardown.cjs',
  use: {
    baseURL: WEB_URL,
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
    actionTimeout: 15_000,
    navigationTimeout: 30_000,
  },
  projects: [
    // Signs each seeded role in once and saves the session (login is rate limited per username).
    { name: 'setup', testMatch: /auth\.setup\.ts/ },
    {
      name: 'chromium',
      use: { ...devices['Desktop Chrome'] },
      dependencies: ['setup'],
    },
  ],
  // Started in order, both before globalSetup. The API comes last: it creates the throwaway database, and a webServer
  // that fails to start skips globalTeardown, so nothing that can fail runs after the database exists.
  webServer: [
    {
      // The frontend's Vite dev server; /api is proxied to the API on the same origin (see scripts/start-frontend.mjs).
      command: 'node scripts/start-frontend.mjs',
      url: WEB_URL,
      reuseExistingServer: false,
      timeout: 120_000,
    },
    {
      // Builds the API, creates the throwaway database and runs the API against it (see scripts/start-backend.cjs).
      command: 'node scripts/start-backend.cjs',
      // Checked through the frontend's proxy: the browser's exact path to the API.
      url: `${WEB_URL}/api/health`,
      reuseExistingServer: false,
      timeout: 20 * 60_000, // may wait for the shared backend build lock
      stdout: 'pipe',
      stderr: 'pipe',
      gracefulShutdown: { signal: 'SIGTERM', timeout: 5_000 },
    },
  ],
})
