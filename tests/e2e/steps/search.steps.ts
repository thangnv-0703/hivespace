import { expect, type Page } from '@playwright/test'
import { When, Then, type World } from '../support/fixtures'

// FEAT-018: SCR-STF-001, SCR-STF-002 and the shell's header search and category strip. Labels match the English copy.
// Below lg the price filter is in the "Filters" panel and the sub-categories are chips above the results.

const seller = (path: string) => `${process.env.SELLER_URL}${path}`
const phone = (page: Page) => page.viewportSize()!.width < 1024
const jacket = (world: World, number: number) => `Áo khoác gió ${world.run} mẫu ${number}`
const cards = (page: Page) => page.getByTestId('product-card')

/** Calls the seller API from the seller centre's own page, so the browser resolves the host and sends the BFF cookie. */
async function sellerApi(page: Page, method: 'POST' | 'PUT' | 'GET', path: string, body?: unknown) {
  return page.evaluate(
    async ({ method, path, body }) => {
      const response = await fetch(path, {
        method,
        headers: { 'X-HS-CSRF': '1', 'Content-Type': 'application/json', 'Idempotency-Key': crypto.randomUUID() },
        body: body === undefined ? undefined : JSON.stringify(body),
      })
      return { status: response.status, data: await response.json() }
    },
    { method, path, body },
  )
}

async function leafCategory(page: Page): Promise<number> {
  const list = async (query: string) => (await sellerApi(page, 'GET', `/v1/categories${query}`)).data.items as { id: number; name: { en: string } }[]
  const top = (await list('')).find((c) => c.name.en === 'Toys - Mother & Baby')!
  return (await list(`?parentId=${top.id}`)).find((c) => c.name.en === 'Pregnancy Preparation')!.id
}

const product = (categoryId: number, title: string, amount: number) => ({
  categoryId,
  title,
  description: 'Chống nước nhẹ, mặc đi mưa.',
  attributes: [],
  options: [],
  variants: [{ optionValues: [], price: { amount, currency: 'VND' }, stock: 5 }],
})

async function createProduct(page: Page, body: unknown): Promise<string> {
  const created = await sellerApi(page, 'POST', '/v1/seller/products', body)
  expect(created.status, JSON.stringify(created.data)).toBe(201)
  return created.data.productId
}

When('the seller lists 22 jackets priced from 100,000 to 310,000 VND', async ({ page, world }) => {
  world.run = `e2e${Date.now()}${Math.floor(Math.random() * 1000)}`
  const categoryId = await leafCategory(page)
  // Catalog hears about the payout through an event and refuses to publish until then (nothing is saved), so try again.
  await expect(async () => {
    await createProduct(page, product(categoryId, jacket(world, 1), 100_000))
  }).toPass({ timeout: 45_000 })
  for (let number = 2; number <= 22; number++) {
    await createProduct(page, product(categoryId, jacket(world, number), 90_000 + number * 10_000))
  }
  await expect
    .poll(async () => (await (await page.request.get(`/v1/search?q=${world.run}`)).json()).page?.total, { timeout: 60_000 })
    .toBe(22)
})

When('a visitor who is not signed in opens the home page', async ({ page, context, world }) => {
  // The seller comes back at the end of the scenario.
  world.sellerCookies = await context.cookies()
  await context.clearCookies()
  await page.goto('/')
})

Then('the home page shows the banner, every top-level category and the newest products', async ({ page, world }) => {
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Shopping made easy on HiveSpace')
  const top = (await (await page.request.get('/v1/search/categories/top')).json()).items
  await expect(page.getByTestId('category-tile')).toHaveCount(top.length)
  await expect(cards(page)).toHaveCount(20)
  await expect(cards(page).filter({ hasText: world.run! }).first()).toBeVisible()
  await page.getByRole('button', { name: 'Browse categories' }).click()
  await expect(page.getByRole('heading', { name: 'Categories' })).toBeFocused()
})

Then('the category strip shows only what fits on one line', async ({ page }) => {
  const strip = page.getByTestId('category-strip')
  const top = (await (await page.request.get('/v1/search/categories/top')).json()).items
  await expect(strip.getByRole('link').first()).toBeVisible()
  const shown = await strip.getByRole('link').count() // hidden items are out of the accessibility tree
  expect(shown).toBeLessThan(top.length)
  if (page.viewportSize()!.width < 400) expect(shown).toBeLessThanOrEqual(3)
  expect((await strip.boundingBox())!.height).toBeLessThanOrEqual(46)
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBeLessThanOrEqual(0)
})

When('the visitor loads more products', async ({ page, world }) => {
  world.shownBefore = await cards(page).count()
  await page.getByRole('button', { name: 'Load more' }).click()
})

Then('the next newest products are added', async ({ page, world }) => {
  await expect.poll(() => cards(page).count()).toBeGreaterThan(world.shownBefore!)
  expect(await cards(page).count()).toBeLessThanOrEqual(world.shownBefore! + 20)
})

When('the visitor opens the {string} category tile', async ({ page }, name: string) => {
  await page.getByTestId('category-tile').getByRole('link', { name, exact: true }).click()
})

When('the visitor opens the {string} category from the home page', async ({ page }, name: string) => {
  await page.goto('/')
  await page.getByTestId('category-tile').getByRole('link', { name, exact: true }).click()
})

Then('the breadcrumb reads {string}', async ({ page }, trail: string) => {
  // Category names hold " - " but no commas.
  await expect(page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('listitem')).toHaveText(trail.split(', '))
})

Then('the results include the jackets', async ({ page, world }) => {
  await expect(cards(page).filter({ hasText: world.run! }).first()).toBeVisible()
})

const subcategories = (page: Page) => page.getByTestId(phone(page) ? 'subcategory-chips' : 'category-tree')

When('the visitor opens the sub-category {string}', async ({ page }, name: string) => {
  await subcategories(page).getByRole('link', { name, exact: true }).click()
})

Then('there is no sub-category list and no filter panel', async ({ page, world }) => {
  await expect(cards(page).filter({ hasText: world.run! }).first()).toBeVisible()
  await expect(page.getByTestId('category-tree')).toHaveCount(0)
  await expect(page.getByTestId('subcategory-chips')).toHaveCount(0)
  await expect(page.getByTestId('open-filters')).toHaveCount(0)
  await expect(page.getByText('Price range')).toHaveCount(0)
})

When('the visitor presses {string} in the breadcrumb', async ({ page }, name: string) => {
  await page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('link', { name, exact: true }).click()
})

Then('a deeper category can be reached from the sub-category list', async ({ page }) => {
  const crumbs = page.getByRole('navigation', { name: 'Breadcrumb' }).getByRole('listitem')
  await expect(crumbs).toHaveCount(2)
  if (phone(page)) {
    // One level of chips at a time; the price filter sits in the panel.
    await expect(page.getByTestId('open-filters')).toBeVisible()
    await subcategories(page).getByRole('link').first().click()
    await expect(crumbs).toHaveCount(3)
    return
  }
  const tree = page.getByTestId('category-tree')
  const toggle = tree.getByRole('button', { name: /^Expand / }).first()
  const opened = (await toggle.getAttribute('aria-label'))!.replace(/^Expand /, '')
  await toggle.click()
  await expect(toggle).toHaveAttribute('aria-expanded', 'true')
  const child = tree.locator(`#${await toggle.getAttribute('aria-controls')}`).getByRole('link').first()
  const name = (await child.innerText()).trim()
  await child.click()
  await expect(crumbs).toHaveText(['Home', 'Home & Living', opened, name])
})

async function search(page: Page, text: string) {
  // The phone keeps the field behind the search icon.
  const field = page.getByRole('searchbox', { name: 'Search products' }).filter({ visible: true })
  if ((await field.count()) === 0) await page.getByRole('banner').getByRole('button', { name: 'Search' }).click()
  await field.fill(text)
  await field.press('Enter')
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`Results for "${text}"`)
}

When('the visitor searches for the jackets without diacritics', async ({ page, world }) => {
  await search(page, `ao khoac ${world.run}`)
})

When('the visitor searches for the jackets with diacritics', async ({ page, world }) => {
  await search(page, `áo khoác ${world.run}`)
})

When('the visitor searches for something no shop sells', async ({ page, world }) => {
  await search(page, `khongco${world.run}`)
})

Then('{int} of the {int} jackets are shown', async ({ page }, shown: number, total: number) => {
  await expect(page.getByTestId('result-count')).toHaveText(`${total} products`)
  await expect(cards(page)).toHaveCount(shown)
})

Then('all {int} jackets are shown', async ({ page }, total: number) => {
  await expect(cards(page)).toHaveCount(total)
  await expect(page.getByRole('button', { name: 'Load more' })).toHaveCount(0)
})

When('the visitor filters the price from {int} to {int}', async ({ page }, from: number, to: number) => {
  if (phone(page)) await page.getByTestId('open-filters').click()
  const scope = phone(page) ? page.getByRole('dialog') : page.getByRole('main')
  await scope.getByRole('textbox', { name: 'From' }).fill(String(from))
  await scope.getByRole('textbox', { name: 'To' }).fill(String(to))
  await scope.getByRole('button', { name: 'Apply' }).click()
  await expect(page).toHaveURL(new RegExp(`minPrice=${from}&maxPrice=${to}`))
})

When('the visitor sorts by {string}', async ({ page }, label: string) => {
  await page.getByRole('combobox', { name: 'Sort by' }).selectOption({ label })
})

Then('{int} jackets are listed, the first priced {string}', async ({ page, world }, total: number, price: string) => {
  await expect(page).toHaveURL(/\/search\?.*minPrice=100000&maxPrice=140000&sort=price_desc/)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(`Results for "áo khoác ${world.run}"`)
  await expect(page.getByTestId('result-count')).toHaveText(`${total} products`)
  await expect(cards(page)).toHaveCount(total)
  await expect(cards(page).first()).toContainText(price)
  await expect(cards(page).first()).toContainText('No reviews yet')
  await expect(cards(page).first()).toContainText(world.shopName!)
  await expect(page.getByRole('combobox', { name: 'Sort by' })).toHaveValue('price_desc')
})

When('the visitor opens the first product and comes back', async ({ page }) => {
  const title = (await cards(page).first().locator('.line-clamp-2').innerText()).trim()
  await cards(page).first().click()
  await expect(page).toHaveURL(/\/products\/[0-9a-f-]+$/)
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(title)
  await page.goBack()
})

Then('the page says no products match and how to broaden the search', async ({ page }) => {
  await expect(page.getByTestId('no-results')).toContainText('No matching products')
  await expect(page.getByTestId('no-results')).toContainText('Try shorter or different keywords, or remove some filters.')
  await expect(page.getByTestId('result-count')).toHaveText('0 products')
})

Then('a new product, its new name, its deactivation and its reactivation each reach search within 60 seconds', async ({ page, world }) => {
  // The visitor part cleared the cookies; put the seller's session back.
  await page.context().addCookies(world.sellerCookies!)
  await page.goto(seller('/products'))
  const found = async (word: string) => (await (await page.request.get(`/v1/search?q=${word}`)).json()).page?.total
  const reaches = (word: string, total: number) => expect.poll(() => found(word), { timeout: 60_000, intervals: [500, 1000] }).toBe(total)

  const categoryId = await leafCategory(page)
  const productId = await createProduct(page, product(categoryId, `Ô gấp moi${world.run}`, 90_000))
  await reaches(`moi${world.run}`, 1)

  const saved = (await sellerApi(page, 'GET', `/v1/seller/products/${productId}`)).data
  const renamed = await sellerApi(page, 'PUT', `/v1/seller/products/${productId}`, {
    ...product(categoryId, `Ô gấp sua${world.run}`, 90_000),
    version: saved.version,
    variants: [{ variantId: saved.variants[0].variantId, optionValues: [], price: { amount: 90_000, currency: 'VND' } }],
  })
  expect(renamed.status, JSON.stringify(renamed.data)).toBe(200)
  await reaches(`sua${world.run}`, 1)
  await reaches(`moi${world.run}`, 0)

  expect((await sellerApi(page, 'PUT', `/v1/seller/products/${productId}/status`, { status: 'inactive' })).status).toBe(200)
  await reaches(`sua${world.run}`, 0)
  expect((await sellerApi(page, 'PUT', `/v1/seller/products/${productId}/status`, { status: 'active' })).status).toBe(200)
  await reaches(`sua${world.run}`, 1)
})
