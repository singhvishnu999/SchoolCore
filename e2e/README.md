# End-to-end tests (Playwright)

Real-browser tests (Chromium) for the API in `backend/SchoolFeeBackend` and the React app in `frontend/`.

## Run locally

Prerequisites: Node 20, .NET 9 SDK, PostgreSQL running locally, `npm install` already done in `frontend/`.

```bash
cd e2e
npm install
npx playwright install chromium   # one-time browser download
npx playwright test               # whole suite (about 1.5 min)
npx playwright test tests/auth.spec.ts --headed
npx playwright show-report        # HTML report; traces are kept for failed tests
```

## What happens on a run

1. **Throwaway database.** `playwright.config.ts` picks a new name `schoolfee_e2e_<utc timestamp>_<random>`
   (env `E2E_DB_NAME`). Your own database is never touched: only databases matching that pattern are created or
   dropped. The PostgreSQL server comes from `E2E_DB_SERVER`
   (e.g. `Host=localhost;Port=5432;Username=postgres;Password=postgres`). If it is not set, the host, port, user and
   password from `backend/SchoolFeeBackend/appsettings.Development.json` are used (not its database).
2. **Servers.** These are started in order as Playwright `webServer`s. Playwright starts webServers before
   `globalSetup`, so the scripts do the preparation themselves:
   - `scripts/start-frontend.mjs` runs the frontend's own Vite dev server on port **5174** and proxies `/api` to the
     API, so the app talks to the API on its own origin (`VITE_API_BASE_URL=/api`). The proxy is needed because
     `frontend/index.html` has a CSP with `connect-src 'self' http://localhost:5000`, which makes the browser block a
     cross-origin API on any other port. Same-origin `/api` also matches production, where the API serves the SPA.
   - `scripts/start-backend.cjs` builds the API into `e2e/.backend-build`. While building it holds the shared build
     lock `backend/.buildlock`, an atomic `mkdir` that it retries every 20 s, and it retries a failed build up to 6
     times. Then it creates the database and runs the dll on port **5055** in `Development`, which applies the
     migrations and the demo seed. Because the dll runs from outside `bin/`, other builds are never blocked.
     `E2E_BACKEND_DLL=/path/SchoolFeeBackend.dll` skips the build.
3. **Sign-in once per role.** The `setup` project (`tests/auth.setup.ts`) signs in `vishnu.admin`, `admin.rps` and
   `staff.meena` through the login form and saves `.auth/<role>.json`. The specs reuse those sessions. The API allows
   about 10 login attempts per username per 10 minutes.
4. **Teardown.** `global-teardown.cjs` drops the database `WITH (FORCE)`. If the API exits on its own, its start
   script drops the database too. A run that was killed can leave one behind. The next run drops `schoolfee_e2e_*`
   databases older than 3 hours, or you can run `npm run drop-stale-dbs` while no run is in progress.

Ports: `E2E_API_PORT` (default 5055) and `E2E_WEB_PORT` (default 5174). Both servers are always started fresh
(`reuseExistingServer: false`), and a port that is already in use fails the run.

## Tests

| Spec | Covers |
| --- | --- |
| `auth.spec.ts` | Sidebar per role (SuperAdmin: School Config/Users; Admin: My School/Users, no other school; Staff: no Users/Audit Log); a wrong password shows an error; logout ends the session; a deep link while signed out leads back after login |
| `superadmin-setup.spec.ts` | SuperAdmin creates a school (current academic year), a class, an Admin and a Staff. The new Admin, in a fresh browser, sees only their school: no school filter, no students, and another school's student URL shows "Student not found" |
| `school-setup-wizard.spec.ts` | SuperAdmin runs the setup wizard (Set up new school → school → quick-filled classes → tuition copied to all → transport → first Admin → summary); the summary survives a reload, going back shows saved classes, no "Continue setup" link afterwards. The new Admin sees only that school and cannot open the wizard |
| `fee-collection.spec.ts` | Admin adds a student, opens the ledger, collects a fee (amount pre-filled with the due, explicit confirmation), "Print receipt" opens the receipt (school name, receipt number, father's name, amount in words) and prints once; the balance goes down; overpaying is blocked; the concession field is shown. Staff finds a student by keyboard (F2, admission number, ↓, Enter), pays with Enter/Esc/Enter, prints, switches to the 80 mm layout which survives a reload, and "Next student" returns to an empty search; `?studentId=` preselects a student. Staff has no concession field |
| `import.spec.ts` | Generates an `.xlsx` with the headers the import service reads. The dry run shows the counts and saves nothing; Confirm import saves the students, which then appear in the list |
| `users.spec.ts` | Admin can only create Staff (no school picker). Admin has every action on own-school Staff and none on Admin rows (another Admin, themselves). Other schools' users and SuperAdmins are not listed |
| `student-profile.spec.ts` | Admin opens a student profile from the list (name link): header, Overview with the date of birth, Fees/Payments/History tabs by click and keyboard, `?tab=` survives a reload, editing the date of birth shows in History. Staff gets no History tab even with `?tab=history` |
| `audit-log.spec.ts` | Admin sees the "students" and "payments" audit entries for a student and a payment just created |

Every test creates its own uniquely named data, so the tests run in parallel and in any order. Assertions use what a
user sees (roles, labels, text). Some forms render `<label>` without `htmlFor`; for those, `field()` in
`tests/helpers.ts` finds the control right after the label. Receipt numbers are only checked to be present, not their
format.
