# Rohtas ERP — Frontend

React + TypeScript frontend for the multi-school fee-management ERP described in
`Rohtas_ERP_Architecture_Blueprint.md` and `Rohtas_ERP_Database_Design_Document.md`.

It's a **complete, runnable app** — every screen listed in the blueprint's frontend
table is implemented and wired to the ASP.NET backend.

## Quick start

```bash
npm install
cp .env.example .env
npm run dev
```

Open the printed local URL. The frontend now requires the backend to be available at
`VITE_API_BASE_URL`.

| Username       | Role       |
| -------------- | ---------- |
| `admin.rps`    | Admin      |
| `staff.meena`  | Staff      |
| `vishnu.admin` | SuperAdmin |

## What's implemented

- **Auth** — login screen, JWT stored in `localStorage`, role-scoped nav and route guards (`Admin` / `Staff` / `Accountant` / `SuperAdmin`), matching the roles in the DB design doc.
- **Executive Dashboard** — KPI cards + collection-by-month and collection-by-class charts (Recharts).
- **Student Directory** — search by name/admission no., filter by class.
- **Student Ledger** — full charge + payment history per student, live balance.
- **Collect Fee** — the unified single-form flow: pick student → see Total Due → enter amount/mode/concession → submit. Runs the same FIFO allocation logic described in the architecture doc (oldest `due_date` first) on the backend.
- **Receipt viewer** — printable receipt, itemized by what the payment was applied against.
- **Defaulter Dashboard** — class-filterable pending list.
- **Concession Report**, **Charge Rules**, **Audit Log**, **User Management** — Admin/SuperAdmin-only screens.

## Project structure

```
src/
  api/            Real backend API client (client.ts), generated contract (schema.d.ts, contract.ts)
                  index.ts is the single facade every page imports from
  components/
    layout/       Sidebar, Topbar, AppShell
    common/       StatCard, StampBadge, Guards, loading/empty states
  context/        AuthContext (login/logout/role checks)
  pages/          One file per screen, matches the routes in router.tsx
  types/          Domain type names, aliases of the generated API types
  lib/            formatting utils, TanStack Query client
```

## Connecting the real .NET API

1. Set `VITE_API_BASE_URL` to your API's base URL in `.env`.
2. Start the ASP.NET backend from `backend/SchoolFeeBackend`.
3. Run the frontend with `npm run dev`.

## API contract (generated types)

The frontend's API types are generated from the backend's OpenAPI document, so they cannot drift from what the API
really sends:

- `openapi.json` — the OpenAPI document, produced from `backend/SchoolFeeBackend` (Swashbuckle, build-time generation:
  no database or running server needed). Endpoint metadata (`.WithName`, `.Produces...`) lives in `Endpoints/*.cs`;
  generation options in `Infrastructure/OpenApiSetup.cs`.
- `src/api/schema.d.ts` — TypeScript types generated from it with `openapi-typescript`.
- `src/api/contract.ts` — `callApi(method, path, { path, query, body })`, typed against those paths, on top of the shared
  axios client in `src/api/client.ts`; `src/types/index.ts` re-exports the schemas under the names the pages use.

After changing a backend endpoint or DTO, regenerate and commit both files (needs the .NET 9 SDK):

```bash
npm run generate:api                 # build the backend, write openapi.json and src/api/schema.d.ts
npm run generate:api -- --types-only # only regenerate src/api/schema.d.ts from openapi.json
```

CI runs `npm run generate:api` and fails if `openapi.json` or `src/api/schema.d.ts` differ from what is committed.
Never edit them by hand.

## Backend server

The backend project lives in `backend/SchoolFeeBackend`. It uses ASP.NET Core with PostgreSQL
and seeds a demo tenant with the same sample school, students, charges, payments, users,
charge rules, and audit log shape as the frontend mock.

To run the backend locally:

1. Install PostgreSQL and create a database named `SchoolFeeBackend`.
2. Copy `backend/SchoolFeeBackend/appsettings.json` as needed and update the
   `ConnectionStrings:DefaultConnection` entry.
3. From the repo root, run:

```bash
cd backend/SchoolFeeBackend
dotnet run
```

The backend will listen on the default ASP.NET port, and the frontend can connect to it
via `VITE_API_BASE_URL=http://localhost:5000/api`.

## Design notes

Visual language is a "ledger book" theme intentionally, not a generic admin-dashboard
look: ink navy + warm gold + cream paper, a serif display face (Fraunces) for numbers
and headings, status shown as ink-stamp-style badges. Tailwind tokens for all of this
live in `tailwind.config.ts` under the `ledger` color namespace — change them there to
re-theme the whole app.

## Known gaps (intentionally out of scope for this pass)

- No automated tests yet.
- Fee/Transport Structure editor and Admission Register screens aren't built out —
  same pattern as `ChargeRulesPage.tsx`, straightforward to add.
- Real JWT validation, token refresh, and payment voiding UI are stubbed for when the
  .NET backend is live.
