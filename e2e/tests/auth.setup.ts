import { test as setup } from '@playwright/test'
import { USERS, login, storageStateFor, type SeedRole } from './helpers'

// Sign each seeded role in once and save the session cookie; specs reuse it via storageState.
// (The API allows ~10 login attempts per username per 10 minutes, so specs must not sign in per test.)
for (const role of Object.keys(USERS) as SeedRole[]) {
  setup(`sign in as ${USERS[role].username}`, async ({ page }) => {
    await login(page, USERS[role].username, USERS[role].password)
    await page.context().storageState({ path: storageStateFor(role) })
  })
}
