import { readFileSync } from 'node:fs'
import { expect, test } from '@playwright/test'

// The committed category tree (FEAT-014). Categories reach the database only through the operator's load (UC-020), which
// the AppHost runs at start-up for this suite (playwright.config.ts). Array order is sibling order.
const tree = JSON.parse(readFileSync(new URL('../../../data/category-tree/categories.json', import.meta.url), 'utf8')) as {
  categories: { externalParentCategoryId: number | null; name: { vi: string; en: string } }[]
}
const rootNames = tree.categories.filter((c) => c.externalParentCategoryId === null).map((c) => c.name)

// The walking skeleton's done-when, browser half (docs/implementation-plan.md §2):
// the storefront shell renders with the design tokens and shows data that came
// through gateway → Catalog → Postgres; the language switch works; the seller centre loads on its own host (ADR-0027).

test('storefront shows the root categories from the database, in vi and en', async ({ page, request }) => {
  // The load runs beside the gateway's start-up, and the category strip fetches only once, so wait for the data first.
  await expect
    .poll(
      async () => {
        // The home grid reads Search-AI's copy of the tree.
        const response = await request.get('/v1/search/categories/top')
        return response.ok() ? ((await response.json()) as { items: unknown[] }).items.length : 0
      },
      {
        message:
          'The category tree is not loaded. On an already running AppHost, start catalog-load-categories from the dashboard; if it reports the load as refused, reset the local Catalog database (data/category-tree/README.md).',
        timeout: 45_000,
      },
    )
    .toBe(rootNames.length)

  await page.addInitScript(() => localStorage.setItem('hs-locale', 'vi'))
  await page.goto('/')

  await expect(page.getByTestId('brand').getByRole('img', { name: 'HiveSpace' }).first()).toBeVisible()
  // The grid puts the categories with the most products first (BR-018-17), so only the set is fixed.
  const tiles = async () => (await page.getByTestId('category-tile').allInnerTexts()).map((text) => text.trim()).sort()
  await expect.poll(tiles).toEqual(rootNames.map((name) => name.vi).sort())

  // Below md the language switcher lives in the collapsed menu; the toggle's label depends on the locale, its target does not.
  const menuToggle = page.locator('button[aria-controls="storefront-menu"][aria-expanded="false"]')
  if (await menuToggle.isVisible()) await menuToggle.click()
  // The header renders one switcher per breakpoint; only one of them is visible.
  await page.getByTestId('language-switcher').filter({ visible: true }).click()
  await page.getByRole('menuitemradio', { name: 'English' }).click()
  await expect.poll(tiles).toEqual(rootNames.map((name) => name.en).sort())
  await expect(page.locator('html')).toHaveAttribute('lang', 'en')
})

test('the shell uses the design tokens (brand colour from tokens.json)', async ({ page }) => {
  await page.goto('/')

  // tokens.json color.brand.500 = #465fff reaches the page as a CSS variable
  const brand500 = await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--color-brand-500').trim())
  expect(brand500).toBe('#465fff')
})

const sellerUrl = process.env.SELLER_URL ?? 'http://seller.localhost:5080'

test('the seller centre host serves its own app and sends a visitor to sign in', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('hs-locale', 'en'))
  // Every seller-centre page needs a signed-in seller (FEAT-009 AC-12): a visitor is sent to sign in and returns to the same page.
  // The signed-in sidebar and deep links are covered by features/register-shop.feature.
  await page.goto(`${sellerUrl}/no-such-page`)

  await expect(page).toHaveURL(/\/signin\?returnUrl=.*client_id%3Dhivespace-seller/)
})

test('the storefront links to the seller centre host', async ({ page, viewport }) => {
  test.skip((viewport?.width ?? 0) < 768, 'the header link is in the collapsed menu below md')
  await page.goto('/')

  await expect(page.getByRole('link', { name: /Kênh người bán|Seller centre/ }).first()).toHaveAttribute('href', `${sellerUrl}/`)
})

test('unknown storefront paths show the 404 page', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('hs-locale', 'en'))
  await page.goto('/no-such-page')

  await expect(page.getByRole('alert')).toContainText('Page not found')
})
