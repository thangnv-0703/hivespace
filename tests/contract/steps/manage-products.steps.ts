import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { Given, Then, When, type DataTable } from '@cucumber/cucumber'
import type { ContractWorld } from '../support/world.ts'
import { create, details, seedSeller, setPath, validProduct } from './products.steps.ts'

// Steps for contracts/features/catalog/manage-products, product-stock and product-status.feature (FEAT-013). Inventory is
// the fake of support/inventory-fake.ts. A variant is named by its option values joined with "/", or "default".

const category = 1795
const variantName = (optionValues: string[]) => optionValues.join('/') || 'default'

const inventory = (world: ContractWorld) => world.service.inventory!

function token(world: ContractWorld) {
  const minted = world.service.issuer!.mint({ sub: world.seller!.userId, roles: world.seller!.roles })
  world.sentTokens.push(minted)
  return minted
}

interface RequestOptions { body?: unknown; language?: string; key?: string; anonymous?: boolean }

async function request(world: ContractWorld, method: string, route: string, { body, language, key, anonymous }: RequestOptions = {}) {
  const headers: Record<string, string> = {}
  if (!anonymous) headers.authorization = `Bearer ${token(world)}`
  if (body !== undefined) headers['content-type'] = 'application/json'
  if (language) headers['accept-language'] = language
  if (key) headers['idempotency-key'] = key
  world.response = await fetch(`${world.service.baseUrl}/v1/seller/products${route}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await world.response.text()
  world.body = text.length > 0 ? JSON.parse(text) : undefined
}

/** Everything Catalog stores for the product, and how many events it has staged. */
async function stored(world: ContractWorld) {
  const rows = async (sql: string, values: unknown[] = [world.productId]) => (await world.service.db.query(sql, values)).rows
  return {
    product: await rows('select to_jsonb(p) as row from products p where "Id" = $1'),
    variants: await rows('select to_jsonb(v) as row from variants v where "ProductId" = $1 order by "Id"'),
    options: await rows('select to_jsonb(o) as row from product_options o where "ProductId" = $1 order by "Position"'),
    attributes: await rows('select to_jsonb(a) as row from product_attribute_values a where "ProductId" = $1 order by "AttributeId", "Position"'),
    events: await rows('select count(*)::int as n from outbox', []),
  }
}

/** A request that may change the product: remembers what was stored before it. */
async function change(world: ContractWorld, route: string, options: RequestOptions) {
  world.storedBefore = await stored(world)
  await request(world, 'PUT', `/${world.productId}${route}`, options)
}

/** Every variant the product has had, live ones first. */
async function variantRows(world: ContractWorld) {
  const found = await world.service.db.query(
    'select "Id" as id, "OptionValues" as "optionValues", "RemovedAt" as "removedAt" from variants where "ProductId" = $1 order by "RemovedAt" is not null, "Position"',
    [world.productId],
  )
  return found.rows as { id: string; optionValues: string[]; removedAt: Date | null }[]
}

async function variantId(world: ContractWorld, name: string) {
  const row = (await variantRows(world)).find((v) => variantName(v.optionValues) === name)
  assert.ok(row, `the product has no variant "${name}"`)
  return row.id
}

/** Creates a product through the API, then gives the fake the stock Inventory would create from VariantCreated. */
async function addProduct(world: ContractWorld, product: unknown) {
  world.product = product
  await create(world, { token: token(world) })
  assert.equal(world.response!.status, 201, JSON.stringify(world.body))
  world.productId = world.body.productId
  const events = await world.service.db.query(
    `select "Envelope"->'data' as data from outbox where "EventType" like 'VariantCreated%' and "Envelope"->'data'->>'productId' = $1`,
    [world.productId],
  )
  assert.ok(events.rows.length > 0, 'the create staged no VariantCreated event')
  for (const { data } of events.rows) inventory(world).set(data.variantId, data.onHand)
  world.createdVariantIds = events.rows.map((r) => r.data.variantId)
}

async function addProducts(world: ContractWorld, count: number, title: (n: number) => string) {
  for (let n = 1; n <= count; n++) await addProduct(world, { ...validProduct(category), title: title(n) })
}

async function setStatus(world: ContractWorld, status: string) {
  await change(world, '/status', { body: { status } })
}

async function open(world: ContractWorld, id: string) {
  await request(world, 'GET', `/${encodeURIComponent(id)}`)
  if (world.response!.status !== 200) return
  const { version, categoryId, title, description, attributes, options, variants } = structuredClone(world.body)
  world.edit = {
    version, categoryId, title, description, attributes, options,
    variants: variants.map((v: any) => ({ variantId: v.variantId, optionValues: v.optionValues, price: v.price })),
  }
}

async function save(world: ContractWorld, key: string | undefined) {
  world.editKey = key
  await change(world, '', { body: world.edit, key })
}

const editedVariant = (world: ContractWorld, name: string) => {
  const found = world.edit.variants.find((v: any) => variantName(v.optionValues) === name)
  assert.ok(found, `the edit has no variant "${name}"`)
  return found
}

const optionIndex = (world: ContractWorld, name: string) => {
  const index = world.edit.options.findIndex((o: any) => o.name === name)
  assert.ok(index >= 0, `the edit has no option "${name}"`)
  return index as number
}

const vnd = (amount: number) => ({ amount, currency: 'VND' })

// ---- Given ----

Given('the seller has a product {string}', function (this: ContractWorld, title: string) {
  return addProduct(this, { ...validProduct(category), title })
})

Given('the seller has a product {string} with variants:', function (this: ContractWorld, title: string, table: DataTable) {
  const names = table.raw()[0].filter((c) => c !== 'price' && c !== 'stock')
  const rows = table.hashes()
  return addProduct(this, {
    ...validProduct(category),
    title,
    options: names.map((name) => ({ name, values: [...new Set(rows.map((r) => r[name]))] })),
    variants: rows.map((r) => ({ optionValues: names.map((n) => r[n]), price: vnd(Number(r.price)), stock: Number(r.stock) })),
  })
})

Given('the seller has {int} products', { timeout: 240_000 }, function (this: ContractWorld, count: number) {
  return addProducts(this, count, (n) => `Sản phẩm số ${n} của tiệm`)
})

Given('another seller has {int} products', async function (this: ContractWorld, count: number) {
  const { seller, productId, createdVariantIds } = this
  await seedSeller(this, { address: true, payout: true })
  await addProducts(this, count, (n) => `Sản phẩm số ${n} của người khác`)
  Object.assign(this, { seller, productId, createdVariantIds })
})

Given('the product is inactive', async function (this: ContractWorld) {
  await setStatus(this, 'inactive')
  assert.equal(this.response!.status, 200, JSON.stringify(this.body))
})

Given('the inventory has {int} on hand and {int} reserved for variant {string}', async function (this: ContractWorld, onHand: number, reserved: number, name: string) {
  inventory(this).set(await variantId(this, name), onHand, reserved)
})

Given('the inventory is unavailable', function (this: ContractWorld) {
  inventory(this).fail()
})

Given('the inventory is slower than the deadline', function (this: ContractWorld) {
  inventory(this).delay(3_000)
})

Given('the caller is now another seller with a ready shop', function (this: ContractWorld) {
  return seedSeller(this, { address: true, payout: true })
})

Given('the caller is now a signed-in user without the Seller role', function (this: ContractWorld) {
  return seedSeller(this, { address: true, payout: true }, ['Buyer'])
})

Given("the seller's shop no longer has payout details", async function (this: ContractWorld) {
  const updated = await this.service.db.query('update shop_snapshots set "PayoutSet" = false where "ShopId" = $1', [this.seller!.shopId])
  assert.equal(updated.rowCount, 1)
})

// ---- When ----

When('the seller lists their products', function (this: ContractWorld) {
  return request(this, 'GET', '')
})

When('the seller lists their products with {string}', function (this: ContractWorld, query: string) {
  const pairs = query.split('&').map((pair) => {
    const at = pair.indexOf('=')
    return [pair.slice(0, at), pair.slice(at + 1)]
  })
  return request(this, 'GET', `?${new URLSearchParams(pairs)}`)
})

When('a client lists products without a token', function (this: ContractWorld) {
  return request(this, 'GET', '', { anonymous: true })
})

When('the seller opens the product', function (this: ContractWorld) {
  return open(this, this.productId!)
})

When('the seller opens the product id {string}', function (this: ContractWorld, id: string) {
  return open(this, id)
})

When('the edit field {string} is {string}', function (this: ContractWorld, field: string, json: string) {
  setPath(this.edit, field, JSON.parse(json))
})

When('the edit has no version', function (this: ContractWorld) {
  delete this.edit.version
})

When('the edit sets the price of variant {string} to {int}', function (this: ContractWorld, name: string, amount: number) {
  editedVariant(this, name).price = vnd(amount)
})

When('the edit sets the stock of variant {string} to {int}', function (this: ContractWorld, name: string, stock: number) {
  editedVariant(this, name).stock = stock
})

When('the edit adds the value {string} to the option {string} with price {int} and stock {int}', function (this: ContractWorld, value: string, option: string, price: number, stock: number) {
  const index = optionIndex(this, option)
  // One new variant for each combination of the other options.
  const others = new Map<string, string[]>(
    this.edit.variants.map((v: any) => [JSON.stringify(v.optionValues.with(index, value)), v.optionValues.with(index, value)]),
  )
  this.edit.options[index].values.push(value)
  this.edit.variants.push(...[...others.values()].map((optionValues) => ({ optionValues, price: vnd(price), stock })))
})

When('the edit removes the value {string} from the option {string}', function (this: ContractWorld, value: string, option: string) {
  const index = optionIndex(this, option)
  this.edit.options[index].values = this.edit.options[index].values.filter((v: string) => v !== value)
  this.edit.variants = this.edit.variants.filter((v: any) => v.optionValues[index] !== value)
})

When('the edit adds the option {string} with values {string}, each priced {int} with stock {int}', function (this: ContractWorld, name: string, list: string, price: number, stock: number) {
  const values = list.split(',')
  this.edit.options.push({ name, values })
  this.edit.variants = this.edit.variants.flatMap((v: any) =>
    values.map((value) => ({ optionValues: [...v.optionValues, value], price: vnd(price), stock })),
  )
})

When('the seller saves the edit', function (this: ContractWorld) {
  return save(this, randomUUID())
})

When('the seller saves the edit with a new key', function (this: ContractWorld) {
  return save(this, randomUUID())
})

When('the seller saves the edit with the same key', function (this: ContractWorld) {
  return save(this, this.editKey)
})

When('the seller saves the edit without an idempotency key', function (this: ContractWorld) {
  return save(this, undefined)
})

async function setStock(world: ContractWorld, entries: { name: string; onHand: number }[], language?: string) {
  const variants = []
  for (const { name, onHand } of entries) variants.push({ variantId: await variantId(world, name), onHand })
  await change(world, '/stock', { body: { variants }, language })
}

When('the seller sets the stock of variant {string} to {string}', function (this: ContractWorld, name: string, total: string) {
  return setStock(this, [{ name, onHand: Number(total) }])
})

When('the seller sets the stock of variant {string} to {string} in {string}', function (this: ContractWorld, name: string, total: string, language: string) {
  return setStock(this, [{ name, onHand: Number(total) }], language)
})

When('the seller sets the stock:', function (this: ContractWorld, table: DataTable) {
  return setStock(this, table.hashes().map((r) => ({ name: r.variant, onHand: Number(r.onHand) })))
})

When('the seller sets the stock of an unknown variant to {int}', function (this: ContractWorld, onHand: number) {
  return change(this, '/stock', { body: { variants: [{ variantId: randomUUID(), onHand }] } })
})

When('the seller sends an empty stock list', function (this: ContractWorld) {
  return change(this, '/stock', { body: { variants: [] } })
})

When('the seller sets the product status to {string}', function (this: ContractWorld, status: string) {
  return setStatus(this, status)
})

// ---- Then: the list ----

const listed = (world: ContractWorld, title: string) => {
  const row = (world.body.items as any[]).find((p) => p.title === title)
  assert.ok(row, `"${title}" is not listed: ${JSON.stringify(world.body)}`)
  return row
}

Then('the list total is {int}', function (this: ContractWorld, total: number) {
  assert.equal(this.body.page.total, total)
})

Then('the list has {int} items', function (this: ContractWorld, count: number) {
  assert.equal(this.body.items.length, count)
})

Then('the listed titles are {string}', function (this: ContractWorld, titles: string) {
  assert.deepEqual((this.body.items as { title: string }[]).map((p) => p.title), titles.split(','))
})

Then('the listed product {string} has category {int} with Vietnamese and English names', function (this: ContractWorld, title: string, id: number) {
  const { category: found } = listed(this, title)
  assert.equal(found.id, id)
  assert.ok(found.name.vi.length > 0 && found.name.en.length > 0)
})

Then('the listed product {string} is {string} with {int} variants and {int} available', function (this: ContractWorld, title: string, status: string, variants: number, available: number) {
  const row = listed(this, title)
  assert.deepEqual([row.status, row.variantCount, row.availableStock], [status, variants, available])
})

Then('the listed product {string} has the price range {int} to {int}', function (this: ContractWorld, title: string, min: number, max: number) {
  assert.deepEqual(listed(this, title).priceRange, { min: vnd(min), max: vnd(max) })
})

Then('the listed product {string} has an unknown available stock', function (this: ContractWorld, title: string) {
  assert.equal(listed(this, title).availableStock, null)
})

// ---- Then: one product ----

Then('the opened product is {string} in category {int}, {string}, at version {int}', function (this: ContractWorld, title: string, id: number, status: string, version: number) {
  assert.deepEqual([this.body.title, this.body.categoryId, this.body.status, this.body.version], [title, id, status, version])
})

Then('the opened product has a description, attributes and the option {string}', function (this: ContractWorld, option: string) {
  assert.ok(this.body.description.length > 0)
  assert.ok(this.body.attributes.length > 0)
  assert.deepEqual(this.body.options.map((o: { name: string }) => o.name), [option])
})

Then('the product has the variants {string}', function (this: ContractWorld, names: string) {
  assert.deepEqual(this.body.variants.map((v: { optionValues: string[] }) => variantName(v.optionValues)), names.split(','))
})

/** The named variant as the response shows it: a ProductDetail or a StockList. */
async function shown(world: ContractWorld, name: string) {
  const id = await variantId(world, name)
  const found = (world.body.variants as any[]).find((v) => v.variantId === id)
  assert.ok(found, `variant "${name}" is not in the response: ${JSON.stringify(world.body)}`)
  return found
}

Then('the variant {string} has stock {int} on hand, {int} reserved and {int} available', async function (this: ContractWorld, name: string, onHand: number, reserved: number, available: number) {
  assert.deepEqual((await shown(this, name)).stock, { onHand, reserved, available })
})

Then('the variant {string} has an unknown stock', async function (this: ContractWorld, name: string) {
  assert.equal((await shown(this, name)).stock, null)
})

Then('the variant {string} costs {int}', async function (this: ContractWorld, name: string, amount: number) {
  assert.deepEqual((await shown(this, name)).price, vnd(amount))
})

Then('the variant {string} keeps its id', async function (this: ContractWorld, name: string) {
  const { variantId: id } = await shown(this, name)
  assert.ok(this.createdVariantIds.includes(id), `variant "${name}" has a new id`)
})

Then('none of the earlier variants remain', function (this: ContractWorld) {
  const now = (this.body.variants as { variantId: string }[]).map((v) => v.variantId)
  assert.deepEqual(now.filter((id) => this.createdVariantIds.includes(id)), [])
})

Then('the status result is {string} at version {int}', function (this: ContractWorld, status: string, version: number) {
  assert.deepEqual([this.body.productId, this.body.status, this.body.version], [this.productId, status, version])
})

Then('the details include {string} for the removed variant {string}', async function (this: ContractWorld, code: string, name: string) {
  const field = `variants[${await variantId(this, name)}]`
  assert.ok(details(this).some((d) => d.code === code && d.field === field), `details do not include ${code} at ${field}: ${JSON.stringify(this.body)}`)
})

Then('the message of the reservation detail for variant {string} contains {string}', async function (this: ContractWorld, name: string, text: string) {
  const field = `variants[${await variantId(this, name)}]`
  const detail = details(this).find((d) => d.field === field)
  assert.ok(detail?.message?.includes(text), `the detail at ${field} does not mention ${text}: ${JSON.stringify(this.body)}`)
})

// ---- Then: what Catalog stored ----

Then('the stored product is unchanged', async function (this: ContractWorld) {
  assert.ok(this.storedBefore, 'no change was requested before this step')
  assert.deepEqual(await stored(this), this.storedBefore)
})

async function column(world: ContractWorld, name: 'Title' | 'Status') {
  const found = await world.service.db.query(`select "${name}" as value from products where "Id" = $1`, [world.productId])
  return found.rows[0].value as string
}

Then('the stored product title is {string}', async function (this: ContractWorld, title: string) {
  assert.equal(await column(this, 'Title'), title)
})

Then('the stored product status is {string}', async function (this: ContractWorld, status: string) {
  assert.equal(await column(this, 'Status'), status)
})

// ---- Then: what Inventory was asked ----

Then("every call to the inventory carried the seller's token", function (this: ContractWorld) {
  const stockCalls = inventory(this).calls.filter((c) => c.method !== 'GetAvailability')
  assert.ok(stockCalls.length > 0, 'the inventory was not called')
  const sent = this.sentTokens.map((t) => `Bearer ${t}`)
  for (const call of stockCalls) assert.ok(sent.includes(call.authorization!), `${call.method} carried ${call.authorization ?? 'no token'}`)
})

Then('the inventory received no change', function (this: ContractWorld) {
  assert.deepEqual(inventory(this).changes(), [])
})

Then('the inventory received exactly {int} change(s)', function (this: ContractWorld, count: number) {
  assert.equal(inventory(this).changes().length, count)
})

async function idsOf(world: ContractWorld, names: string) {
  const ids = []
  for (const name of names.split(',')) ids.push(await variantId(world, name))
  return ids.sort()
}

Then('the inventory received one change targeting {string}', async function (this: ContractWorld, names: string) {
  const changes = inventory(this).changes()
  assert.equal(changes.length, 1)
  assert.deepEqual(changes[0].targets.map((t) => t.variantId).sort(), await idsOf(this, names))
  assert.deepEqual(changes[0].retire, [])
})

// The targets of such a change (the new variants of a replaced grid) are checked through the stock the product shows.
Then('the inventory received one change retiring {string}', async function (this: ContractWorld, names: string) {
  const changes = inventory(this).changes()
  assert.equal(changes.length, 1)
  assert.deepEqual([...changes[0].retire].sort(), await idsOf(this, names))
})

Then('the inventory has {int} on hand for variant {string}', async function (this: ContractWorld, onHand: number, name: string) {
  assert.equal(inventory(this).get(await variantId(this, name))?.onHand, onHand)
})

Then('the inventory has not retired variant {string}', async function (this: ContractWorld, name: string) {
  assert.equal(inventory(this).get(await variantId(this, name))?.retired, false)
})
