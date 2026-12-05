import assert from 'node:assert/strict'
import { randomUUID } from 'node:crypto'
import { Given, Then, When, type DataTable } from '@cucumber/cucumber'
import type { ContractWorld } from '../support/world.ts'

// Steps for contracts/features/catalog/create-product.feature (FEAT-012). The shop snapshot is seeded by SQL, as the Identity
// events would leave it (D-2); tokens come from the fake issuer the catalog trusts in these runs (T8, D-4).

export interface Detail { field: string; code: string; message?: string }

export const details = (world: ContractWorld) => (world.body?.details ?? []) as Detail[]

export const validProduct = (categoryId: number) => ({
  categoryId,
  title: 'Điện thoại Samsung Galaxy A55',
  description: 'Màn hình 6,6 inch, pin 5000 mAh, bảo hành chính hãng 12 tháng.',
  attributes: [{ attributeId: 1001, valueIds: [5002], texts: [] as string[] }],
  options: [] as { name: string; values: string[] }[],
  variants: [{ optionValues: [] as string[], price: { amount: 150000, currency: 'VND' }, stock: 25 }],
})

/** Sets a value at a path such as `variants[0].price.amount` (missing objects are created). */
export function setPath(target: any, path: string, value: unknown) {
  const keys = path.split(/\.|\[(\d+)\]/).filter((k) => k !== undefined && k !== '')
  let node = target
  for (const key of keys.slice(0, -1)) node = node[key] ??= {}
  node[keys[keys.length - 1]] = value
}

function setAttribute(world: ContractWorld, id: string, valueIds: number[], texts: string[]) {
  const attributes = world.product.attributes as { attributeId: number }[]
  world.product.attributes = [...attributes.filter((a) => a.attributeId !== Number(id)), { attributeId: Number(id), valueIds, texts }]
}

export async function seedSeller(world: ContractWorld, snapshot: { address: boolean; payout: boolean } | null, roles = ['Buyer', 'Seller']) {
  const userId = randomUUID()
  const shopId = randomUUID()
  world.seller = { userId, shopId, roles }
  if (snapshot) {
    await world.service.db.query(
      'insert into shop_snapshots ("ShopId","OwnerUserId","Name","SellerType","PickupAddressSet","PayoutSet","Version","UpdatedAt") values ($1,$2,$3,\'individual\',$4,$5,$6,now())',
      [shopId, userId, `Tiệm ${shopId.slice(0, 8)}`, snapshot.address, snapshot.payout, 3],
    )
  }
}

interface SendOptions { language?: string; token?: string | null; key?: string | null }

export async function create(world: ContractWorld, { language, token, key }: SendOptions = {}) {
  const headers: Record<string, string> = { 'content-type': 'application/json' }
  const bearer = token === undefined ? world.service.issuer!.mint({ sub: world.seller!.userId, roles: world.seller!.roles }) : token
  if (bearer) headers.authorization = `Bearer ${bearer}`
  const idempotencyKey = key === undefined ? randomUUID() : key
  if (idempotencyKey) headers['idempotency-key'] = idempotencyKey
  if (language) headers['accept-language'] = language
  world.idempotencyKey = idempotencyKey ?? undefined
  world.response = await fetch(`${world.service.baseUrl}/v1/seller/products`, { method: 'POST', headers, body: JSON.stringify(world.product) })
  const text = await world.response.text()
  world.body = text.length > 0 ? JSON.parse(text) : undefined
  if (world.response.status === 201 && world.firstProductBody === undefined) world.firstProductBody = world.body
}

// ---- Given ----

Given('a valid product in category {int}', function (this: ContractWorld, categoryId: number) {
  this.product = validProduct(categoryId)
})

Given('a seller whose shop has a pickup address and payout details', function (this: ContractWorld) {
  return seedSeller(this, { address: true, payout: true })
})

Given('a seller whose shop has payout details but no pickup address', function (this: ContractWorld) {
  return seedSeller(this, { address: false, payout: true })
})

Given('a seller whose shop has a pickup address but no payout details', function (this: ContractWorld) {
  return seedSeller(this, { address: true, payout: false })
})

Given('a seller whose shop has neither a pickup address nor payout details', function (this: ContractWorld) {
  return seedSeller(this, { address: false, payout: false })
})

Given('a seller whose shop the catalog does not know yet', function (this: ContractWorld) {
  return seedSeller(this, null)
})

Given('a signed-in user without the Seller role', function (this: ContractWorld) {
  return seedSeller(this, { address: true, payout: true }, ['Buyer'])
})

Given('the product has the options:', function (this: ContractWorld, table: DataTable) {
  const options = table.hashes().map((row) => ({ name: row.name, values: row.values.split(',') }))
  let grid: string[][] = [[]]
  for (const option of options) grid = grid.flatMap((prefix) => option.values.map((v) => [...prefix, v]))
  this.product.options = options
  this.product.variants = grid.map((optionValues) => ({ optionValues, price: { amount: 150000, currency: 'VND' }, stock: 10 }))
})

Given('the product field {string} is {string}', function (this: ContractWorld, path: string, json: string) {
  setPath(this.product, path, JSON.parse(json))
})

Given('the product title is {string}', function (this: ContractWorld, title: string) {
  this.product.title = title
})

Given('the product has no attribute {string}', function (this: ContractWorld, id: string) {
  this.product.attributes = (this.product.attributes as { attributeId: number }[]).filter((a) => a.attributeId !== Number(id))
})

Given('the product attribute {string} has the values {string}', function (this: ContractWorld, id: string, ids: string) {
  setAttribute(this, id, ids.split(',').map(Number), [])
})

Given('the product attribute {string} has the text {string}', function (this: ContractWorld, id: string, text: string) {
  setAttribute(this, id, [], [text])
})

Given('the variant list leaves out its last combination', function (this: ContractWorld) {
  this.product.variants = this.product.variants.slice(0, -1)
})

Given('the variant list repeats its first combination', function (this: ContractWorld) {
  this.product.variants = [...this.product.variants.slice(0, -1), this.product.variants[0]]
})

// ---- When ----

When('the seller creates the product', function (this: ContractWorld) {
  return create(this)
})

When('the seller creates the product in {string}', function (this: ContractWorld, language: string) {
  return create(this, { language })
})

When('the seller creates the product again with the same key', function (this: ContractWorld) {
  return create(this, { key: this.idempotencyKey })
})

When('the seller creates the product without an idempotency key', function (this: ContractWorld) {
  return create(this, { key: null })
})

When('a client creates the product without a token', function (this: ContractWorld) {
  return create(this, { token: null })
})

When('the seller creates the product with an expired token', function (this: ContractWorld) {
  return create(this, { token: this.service.issuer!.mint({ sub: this.seller!.userId, roles: this.seller!.roles }, { expiresIn: -1 }) })
})

When('the seller creates the product with a token signed by another key', function (this: ContractWorld) {
  return create(this, { token: this.service.issuer!.mint({ sub: this.seller!.userId, roles: this.seller!.roles }, { foreignKey: true }) })
})

// ---- Then ----

Then('the product is created as active with {int} variant(s) and total stock {int}', function (this: ContractWorld, variants: number, stock: number) {
  assert.equal(this.body.status, 'active')
  assert.equal(this.body.variantCount, variants)
  assert.equal(this.body.totalStock, stock)
  assert.equal(this.body.title, this.product.title.trim().replace(/\s+/g, ' '))
  assert.match(this.body.productId, /^[0-9a-f-]{36}$/)
})

Then("the product belongs to the seller's shop", async function (this: ContractWorld) {
  const rows = await this.service.db.query('select "ShopId", "Status" from products where "Id" = $1', [this.body.productId])
  assert.deepEqual(rows.rows, [{ ShopId: this.seller!.shopId, Status: 'active' }])
})

Then("the seller's shop has {int} product(s)", async function (this: ContractWorld, count: number) {
  const rows = await this.service.db.query('select count(*)::int as n from products where "ShopId" = $1', [this.seller!.shopId])
  assert.equal(rows.rows[0].n, count)
})

Then('no product exists', async function (this: ContractWorld) {
  const rows = await this.service.db.query('select count(*)::int as n from products')
  assert.equal(rows.rows[0].n, 0)
})

Then('the details include {string} at {string}', function (this: ContractWorld, code: string, field: string) {
  assert.ok(
    details(this).some((d) => d.code === code && d.field === field),
    `details do not include ${code} at ${field}: ${JSON.stringify(this.body)}`,
  )
})

Then('the details are exactly {string} at {string}', function (this: ContractWorld, code: string, field: string) {
  assert.deepEqual(details(this).map((d) => [d.field, d.code]), [[field, code]])
})

Then('the message of the detail at {string} contains {string}', function (this: ContractWorld, field: string, text: string) {
  const detail = details(this).find((d) => d.field === field)
  assert.ok(detail, `no detail at ${field}: ${JSON.stringify(this.body)}`)
  assert.ok(detail.message?.includes(text), `"${detail.message}" does not contain "${text}"`)
})

Then('the message of the detail at {string} is {string}', function (this: ContractWorld, field: string, message: string) {
  const detail = details(this).find((d) => d.field === field)
  assert.ok(detail, `no detail at ${field}: ${JSON.stringify(this.body)}`)
  assert.equal(detail.message, message)
})

Then('the response is the first product', function (this: ContractWorld) {
  assert.deepEqual(this.body, this.firstProductBody)
})
