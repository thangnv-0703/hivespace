import { expect, type Page } from '@playwright/test'
import { Then, When } from '../support/fixtures'

// FEAT-011: SCR-STF-004 on the storefront, reached from the seller centre and from a product page. Labels match the English copy.

const SHOP_URL = /^http:\/\/localhost:\d+\/shops\/[0-9a-f-]{36}$/

/** TAC-011-5: the page has no horizontal scroll at 360 px (and none on desktop either). */
async function expectNoHorizontalScroll(page: Page) {
  expect(await page.evaluate(() => document.documentElement.scrollWidth > document.documentElement.clientWidth)).toBe(false)
}

Then('the storefront shows the shop page of the new shop with its province and no products yet', async ({ page, world }) => {
  expect(world.shopUrl).toMatch(SHOP_URL)
  await page.goto(world.shopUrl!)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(world.shopName!)
  await expect(page).toHaveTitle(`${world.shopName} | HiveSpace`)
  const header = page.getByTestId('shop-header')
  await expect(header).toContainText('Individual seller')
  await expect(header).toContainText('Hanoi')
  await expect(header).toContainText('Joined')
  await expect(page.getByTestId('shop-empty')).toContainText('This shop has no products yet')
  await expectNoHorizontalScroll(page)
})

When('the visitor opens the shop from the product page', async ({ page }) => {
  await page.getByTestId('shop-card').getByRole('link').click()
  await expect(page).toHaveURL(SHOP_URL)
})

Then("the shop page lists the seller's product", async ({ page, world }) => {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(world.shopName!)
  // The list is a read model fed by an event, so it may take a moment to show the new product.
  await expect(async () => {
    await page.reload()
    await expect(page.getByTestId('product-card')).toHaveCount(1, { timeout: 3_000 })
  }).toPass({ timeout: 45_000 })
  await expect(page.getByTestId('product-card')).toContainText('E2E cotton shirt')
  await expect(page.getByTestId('shop-count')).toContainText('1')
  // The shop's own cards do not link to the shop again.
  await expect(page.getByTestId('product-card').getByRole('link')).toHaveCount(1)
  world.shopUrl = page.url()
  await expectNoHorizontalScroll(page)
})

Then('within 60 seconds the shop page shows 0 products', async ({ page, world }) => {
  await expect(async () => {
    await page.goto(world.shopUrl!)
    await expect(page.getByTestId('shop-empty')).toBeVisible({ timeout: 3_000 })
  }).toPass({ timeout: 60_000 })
  await expect(page.getByTestId('shop-count')).toContainText('0')
  await expect(page.getByTestId('product-card')).toHaveCount(0)
})
