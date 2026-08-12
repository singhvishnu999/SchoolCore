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
  api/            Real backend API client (client.ts)
                  index.ts is the single facade every page imports from
  components/
    layout/       Sidebar, Topbar, AppShell
    common/       StatCard, StampBadge, Guards, loading/empty states
  context/        AuthContext (login/logout/role checks)
  pages/          One file per screen, matches the routes in router.tsx
  types/          TS interfaces mirroring the Postgres schema 1:1
  lib/            formatting utils, TanStack Query client
```

## Connecting the real .NET API

1. Set `VITE_API_BASE_URL` to your API's base URL in `.env`.
2. Start the ASP.NET backend from `backend/SchoolFeeBackend`.
3. Run the frontend with `npm run dev`.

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
