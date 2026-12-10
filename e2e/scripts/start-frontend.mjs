// Playwright webServer command for the React app: the frontend's own Vite dev server (its vite.config.ts and
// node_modules), plus a proxy so the browser reaches the API on the SAME origin (/api -> the e2e API port).
//
// Why a proxy: frontend/index.html ships a CSP meta tag with `connect-src 'self' http://localhost:5000`, so a
// cross-origin API on any other port is blocked by the browser. Same-origin /api also mirrors production, where the
// API serves the built SPA itself. Nothing under frontend/ is changed.
import path from 'node:path'
import { createRequire } from 'node:module'
import { fileURLToPath, pathToFileURL } from 'node:url'

const here = path.dirname(fileURLToPath(import.meta.url))
const frontendRoot = path.resolve(here, '..', '..', 'frontend')
const apiPort = process.env.E2E_API_PORT || '5055'
const webPort = Number(process.env.E2E_WEB_PORT || '5174')

// Tailwind resolves its `content` globs (and PostCSS its config) relative to the working directory.
process.chdir(frontendRoot)

// Read by the app as import.meta.env.VITE_API_BASE_URL (process env wins over .env files).
process.env.VITE_API_BASE_URL = '/api'

// Vite's ESM entry ("import" condition of its package exports), resolved from frontend/node_modules.
const requireFromFrontend = createRequire(path.join(frontendRoot, 'package.json'))
const viteDir = path.dirname(requireFromFrontend.resolve('vite/package.json'))
const viteEntry = requireFromFrontend('vite/package.json').exports['.'].import.default
const vite = await import(pathToFileURL(path.join(viteDir, viteEntry)).href)

const server = await vite.createServer({
  root: frontendRoot,
  configFile: path.join(frontendRoot, 'vite.config.ts'),
  clearScreen: false,
  logLevel: 'warn',
  server: {
    port: webPort,
    strictPort: true,
    host: 'localhost',
    proxy: {
      '/api': { target: `http://localhost:${apiPort}`, changeOrigin: false },
    },
  },
})
await server.listen()
console.log(`[e2e frontend] Vite on http://localhost:${webPort} (/api -> http://localhost:${apiPort})`)

const close = async () => {
  await server.close()
  process.exit(0)
}
process.on('SIGINT', close)
process.on('SIGTERM', close)
