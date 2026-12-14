import assert from 'node:assert/strict'
import { Given, Then, When } from '@cucumber/cucumber'
import type { ContractWorld } from '../support/world.ts'

// Steps for contracts/features/identity/public-shop.feature (FEAT-011). A visitor sends no token. Signing in, registering the shop and
// the profile and address saves are in profile.steps.ts, shop.steps.ts and shop-settings.steps.ts.

const address = { contactName: 'Nguyễn Văn An', phone: '0912345678', district: 'Ba Đình', ward: 'Phúc Xá', street: '12 Lê Lợi' }
const payout = { bankName: 'Vietcombank', accountNumber: '0071001234567', accountHolder: 'NGUYEN VAN AN' }
const privateValues = ['Nguyễn Văn An', '0912345678', '+84912345678', 'Ba Đình', 'Phúc Xá', 'Lê Lợi', 'Vietcombank', '4567', 'NGUYEN VAN AN']

async function shopId(world: ContractWorld): Promise<string> {
  if (!world.publicShopId) {
    await world.get('/v1/shops/me')
    world.publicShopId = world.body.shopId as string
  }
  return world.publicShopId
}

let remembered: unknown

Given('the user saved a pickup address with province code {string} and a payout', async function (this: ContractWorld, code: string) {
  await this.put('/v1/shops/me/pickup-address', { ...address, provinceCode: code })
  assert.equal(this.response!.status, 200, JSON.stringify(this.body))
  await this.put('/v1/shops/me/payout', payout)
  assert.equal(this.response!.status, 200, JSON.stringify(this.body))
})

When("a visitor opens the public page of the user's shop", async function (this: ContractWorld) {
  const id = await shopId(this)
  await this.get(`/v1/shops/${id}`, undefined, null)
  this.anonymousShopBody = this.body
})

When('the user opens the public page of their own shop with their token', async function (this: ContractWorld) {
  await this.get(`/v1/shops/${await shopId(this)}`)
})

When('a visitor opens the public page of the shop {string}', async function (this: ContractWorld, id: string) {
  await this.get(`/v1/shops/${encodeURIComponent(id)}`, undefined, null)
})

When('a visitor lists the provinces', async function (this: ContractWorld) {
  await this.get('/v1/provinces', undefined, null)
})

Then('the public shop is named {string} of seller type {string}', function (this: ContractWorld, name: string, sellerType: string) {
  assert.deepEqual([this.body.name, this.body.sellerType], [name, sellerType])
})

Then('the public shop has no description and no province', function (this: ContractWorld) {
  assert.deepEqual([this.body.description, this.body.province], [null, null])
})

Then('the public shop has the description {string}', function (this: ContractWorld, description: string) {
  assert.equal(this.body.description, description.replace(/\\n/g, '\n'))
})

Then('the public shop was joined today', function (this: ContractWorld) {
  const joined = new Date(this.body.joinedAt as string).getTime()
  assert.ok(Math.abs(Date.now() - joined) < 24 * 3600 * 1000, this.body.joinedAt)
})

Then('the public shop has exactly the keys shopId, name, description, sellerType, province and joinedAt', function (this: ContractWorld) {
  assert.deepEqual(Object.keys(this.body).sort(), ['description', 'joinedAt', 'name', 'province', 'sellerType', 'shopId'])
})

Then('the public shop does not contain any of the saved contact, address detail or payout values', function (this: ContractWorld) {
  const text = JSON.stringify(this.body)
  for (const value of privateValues) assert.ok(!text.includes(value), `the public shop carries ${value}`)
})

Then('the public shop is the same as the visitor saw', function (this: ContractWorld) {
  assert.deepEqual(this.body, this.anonymousShopBody)
})

Then('the public shop province is {string}, {string} and {string}', function (this: ContractWorld, code: string, vi: string, en: string) {
  assert.deepEqual(this.body.province, { code, name: { vi, en } })
})

Then('the error body is remembered', function (this: ContractWorld) {
  remembered = this.body
})

Then('the error body is the one remembered', function (this: ContractWorld) {
  assert.deepEqual(this.body, remembered)
})

Then('there are {int} provinces with unique two-digit codes and both names', function (this: ContractWorld, count: number) {
  const items = this.body.items as { code: string; name: { vi: string; en: string } }[]
  assert.equal(items.length, count)
  assert.equal(new Set(items.map((i) => i.code)).size, count)
  for (const item of items) assert.ok(/^[0-9]{2}$/.test(item.code) && item.name.vi.length > 0 && item.name.en.length > 0, JSON.stringify(item))
})
