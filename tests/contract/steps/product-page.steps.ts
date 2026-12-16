import assert from 'node:assert/strict'
import { Given, Then, When } from '@cucumber/cucumber'
import type { ContractWorld } from '../support/world.ts'
import { create, validProduct } from './products.steps.ts'

// Steps for contracts/features/catalog/product-page.feature (FEAT-015). The product is created by the existing seller
// steps; the visitor's requests carry no token.

const category = 1795
const visit = (world: ContractWorld, id: string, suffix = '') =>
  world.get(`/v1/products/${encodeURIComponent(id)}${suffix}`, undefined, null)

Given('the seller has a product described as:', async function (this: ContractWorld, description: string) {
  this.product = { ...validProduct(category), description }
  await create(this)
  assert.equal(this.response!.status, 201, JSON.stringify(this.body))
  this.productId = this.body.productId
})

When('a visitor opens the product page', function (this: ContractWorld) {
  return visit(this, this.productId!)
})

When('a visitor asks for the product\'s availability', function (this: ContractWorld) {
  return visit(this, this.productId!, '/availability')
})

When('a visitor opens the product page of {string}', function (this: ContractWorld, id: string) {
  return visit(this, id)
})

When('a visitor asks for the availability of {string}', function (this: ContractWorld, id: string) {
  return visit(this, id, '/availability')
})

When('the seller opens the product page with their token', function (this: ContractWorld) {
  const token = this.service.issuer!.mint({ sub: this.seller!.userId, roles: this.seller!.roles })
  return this.get(`/v1/products/${this.productId}`, undefined, token)
})

Then('the page shows the title {string}, the seller type {string} and a return window of {int} days', function (this: ContractWorld, title: string, sellerType: string, days: number) {
  assert.deepEqual([this.body.title, this.body.shop.sellerType, this.body.returnWindowDays], [title, sellerType, days])
  assert.ok(this.body.description.length > 0)
  assert.equal(this.body.variants.length, 1)
})

Then('the page\'s category, attribute names and values have Vietnamese and English text', function (this: ContractWorld) {
  assert.ok(this.body.attributes.length > 0, 'the page lists no attribute')
  const texts = [this.body.category.name, ...this.body.attributes.flatMap((a: any) => [a.name, ...a.values])]
  for (const t of texts) assert.ok(t.vi.length > 0 && t.en.length > 0, JSON.stringify(t))
})

Then('the page\'s shop has only an id, a name and a seller type', function (this: ContractWorld) {
  assert.deepEqual(Object.keys(this.body.shop).sort(), ['id', 'name', 'sellerType'])
  assert.equal(this.body.shop.id, this.seller!.shopId)
})

Then('the page\'s description is exactly what the seller wrote', function (this: ContractWorld) {
  assert.equal(this.body.description, this.product.description)
})

async function idOf(world: ContractWorld, value: string) {
  const found = await world.service.db.query('select "Id" as id from variants where "ProductId" = $1 and "OptionValues"[1] = $2', [world.productId, value])
  assert.equal(found.rows.length, 1, `the product has no variant "${value}"`)
  return found.rows[0].id as string
}

async function availability(world: ContractWorld, value: string) {
  const id = await idOf(world, value)
  const item = (world.body.items as any[]).find((i) => i.variantId === id)
  assert.ok(item, `no availability for "${value}": ${JSON.stringify(world.body)}`)
  return [item.state, item.remaining]
}

Then('the availability of variant {string} is {string} with no quantity', async function (this: ContractWorld, value: string, state: string) {
  assert.deepEqual(await availability(this, value), [state, null])
})

Then('the availability of variant {string} is {string} with {int} remaining', async function (this: ContractWorld, value: string, state: string, remaining: number) {
  assert.deepEqual(await availability(this, value), [state, remaining])
})

Then('the page does not mention variant {string}', async function (this: ContractWorld, value: string) {
  assert.equal(this.response!.status, 200, JSON.stringify(this.body))
  assert.ok(!JSON.stringify(this.body).includes(await idOf(this, value)), `variant "${value}" is still in the response`)
})
