import { expect, type Page } from '@playwright/test'
import { When, Then } from '../support/fixtures'

// FEAT-015: SCR-STF-003 on the storefront, reached from the seller's product list (SCR-SEL-003). Labels match the English copy.

const seller = (path: string) => `${process.env.SELLER_URL}${path}`
const title = (shopName: string) => `E2E cotton shirt ${shopName.replace(/\D/g, '')}`
const description = 'Soft cotton shirt for every day.\n<b>giảm giá</b>'

/** The matrix is a table from md up and a stack of cards below it. */
async function fillVariant(page: Page, colour: string, price: string, stock: string) {
  const priceCell = page.getByLabel(`${colour} price`)
  if (await priceCell.isVisible()) {
    await priceCell.fill(price)
    await page.getByLabel(`${colour} stock`).fill(stock)
    return
  }
  const card = page.locator('div.rounded-lg.border').filter({ has: page.locator('p', { hasText: new RegExp(`^\\s*${colour}\\s*$`) }) }).last()
  await card.getByLabel('Price (₫)').fill(price)
  await card.getByLabel('Stock').fill(stock)
}

async function createProduct(page: Page, productTitle: string) {
  await page.goto(seller('/products/new'))
  await page.getByTestId('choose-category').click()
  const picker = page.getByRole('dialog')
  // A leaf of the loaded tree that asks for no attributes.
  for (const name of ['Toys - Mother & Baby', 'Pregnancy Preparation']) {
    await picker.getByRole('button', { name, exact: true }).click()
  }
  await picker.getByTestId('picker-use').click()

  await page.getByLabel(/^Product name/).fill(productTitle)
  await page.getByLabel(/^Description/).fill(description)
  await page.getByTestId('add-option').click()
  await page.getByLabel('Option name').fill('Colour')
  // Typing in the last box adds the next one.
  await page.getByLabel('Add a value').fill('Red')
  await page.getByLabel('Add a value').fill('Blue')
  await fillVariant(page, 'Red', '150000', '3')
  await fillVariant(page, 'Blue', '180000', '0')
  await page.getByTestId('publish').click({ timeout: 5_000 })
  await expect(page.getByTestId('published')).toBeVisible({ timeout: 5_000 })
}

When('the seller publishes a product with a red variant in stock and a blue variant sold out', async ({ page, world }) => {
  // Catalog hears about the payout through an event and refuses to publish until then (nothing is saved), so try again.
  await expect(() => createProduct(page, title(world.shopName!))).toPass({ timeout: 45_000 })
})

/** The list's row actions menu, in whichever of the table and the stacked rows is shown. */
async function chooseRowAction(page: Page, productTitle: string, action: string) {
  await page.goto(seller('/products'))
  await page.getByRole('button', { name: `More actions for ${productTitle}` }).filter({ visible: true }).click()
  await page.getByRole('menuitem', { name: action }).click()
}

When('the seller chooses {string} for the product', async ({ page, world }, action: string) => {
  const newTab = page.context().waitForEvent('page')
  await chooseRowAction(page, title(world.shopName!), action)
  const storefront = await newTab
  await expect(storefront).toHaveURL(/^http:\/\/localhost:\d+\/products\/[0-9a-f-]+$/)
  world.productUrl = storefront.url()
  // The seller's tab stays on the list; the later steps read the storefront in this one.
  await expect(page).toHaveURL(seller('/products'))
  await storefront.close()
  await page.goto(world.productUrl)
  // Inventory hears about the published stock through an event; until then the variants are honestly "unknown".
  const availability = `/v1/products/${page.url().split('/').pop()}/availability`
  await expect
    .poll(async () => (await (await page.request.get(availability)).json()).items.map((item: { state: string }) => item.state).sort(), { timeout: 30_000 })
    .toEqual(['low_stock', 'sold_out'])
  await page.reload()
})

Then("the storefront shows the product's details, shop and return window", async ({ page, world }) => {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(title(world.shopName!))
  await expect(page).toHaveTitle(`${title(world.shopName!)} | HiveSpace`)
  // Line breaks are kept and the markup is text (AC-015-1.2).
  // innerText compared exactly: toHaveText would collapse the line breaks and pass without them.
  expect(await page.getByTestId('description').evaluate((el: HTMLElement) => el.innerText)).toBe(description)
  await expect(page.getByTestId('description').locator('b')).toHaveCount(0)
  const main = page.getByRole('main')
  for (const text of [world.shopName!, 'Individual seller', 'No reviews yet', 'No images yet', 'Returns accepted within 7 days', 'Pregnancy Preparation']) {
    await expect(main).toContainText(text)
  }
})

Then('the price range is shown and a choice is asked for', async ({ page }) => {
  await expect(page.getByTestId('price')).toHaveText('₫150,000 – ₫180,000')
  await expect(page.getByRole('main')).toContainText('Choose Colour to see the price and availability.')
  await expect(page.getByTestId('availability')).toHaveCount(0)
})

When('the visitor chooses the colour {string}', async ({ page }, colour: string) => {
  await page.getByRole('group', { name: /^Colour/ }).getByRole('button', { name: new RegExp(`^${colour}`) }).click()
})

Then('the price is {string} and the availability is {string}', async ({ page }, price: string, availability: string) => {
  await expect(page.getByTestId('price')).toHaveText(price)
  await expect(page.getByTestId('availability')).toHaveText(availability)
})

When('the seller deactivates the product', async ({ page, world }) => {
  await chooseRowAction(page, title(world.shopName!), 'Deactivate')
  await page.getByTestId('confirm-ok').click()
  await expect(page.getByText('Product deactivated').first()).toBeVisible()
})

When("a visitor who is not signed in opens the product's page", async ({ page, context, world }) => {
  await context.clearCookies()
  await page.goto(world.productUrl!)
})

Then('the page says the product is not available and links home', async ({ page }) => {
  await expect(page.getByRole('main')).toContainText("This product isn't available")
  await expect(page.getByRole('main').getByRole('link', { name: /home/i })).toHaveAttribute('href', '/')
})
