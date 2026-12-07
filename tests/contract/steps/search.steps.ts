import assert from 'node:assert/strict'
import { DataTable, Given, Then, When } from '@cucumber/cucumber'
import type { ContractWorld } from '../support/world.ts'

const split = (list: string) => (list === '' ? [] : list.split(','))
const titles = (world: ContractWorld) => (world.body.items as { title: string }[]).map((i) => i.title)

Given('an empty search index', function (this: ContractWorld) {
  this.service.seed!([])
})

// Rows are listed oldest first.
Given('the search index holds these products:', function (this: ContractWorld, table: DataTable) {
  this.service.seed!(
    table.hashes().map((row, index) => ({
      title: row.title,
      description: row.description ?? 'Mô tả.',
      category: Number(row.category ?? 111),
      prices: (row.prices ?? '100000').split(' ').map(Number),
      shop: row.shop ?? 'Tiệm Áo',
      minutes: index,
    })),
  )
})

Given('the search index holds {int} products numbered oldest first', function (this: ContractWorld, count: number) {
  this.service.seed!(
    Array.from({ length: count }, (_, i) => ({
      title: `Sản phẩm ${i + 1}`,
      description: 'Mô tả.',
      category: 111,
      prices: [100000],
      shop: 'Tiệm Áo',
      minutes: i,
    })),
  )
})

When('a shopper searches with {string}', async function (this: ContractWorld, query: string) {
  await this.get(query === '' ? '/v1/search' : `/v1/search?${query}`, undefined, null)
})

When('a shopper requests the top categories', async function (this: ContractWorld) {
  await this.get('/v1/search/categories/top', undefined, null)
})

Then('there are {int} results', function (this: ContractWorld, count: number) {
  assert.equal(this.body.items.length, count)
})

Then('the first result is {string}', function (this: ContractWorld, title: string) {
  assert.equal(titles(this)[0], title)
})

Then('the result titles are {string}', function (this: ContractWorld, expected: string) {
  assert.deepEqual(titles(this), split(expected))
})

Then('the page is {int} of size {int} with {int} matches', function (this: ContractWorld, page: number, pageSize: number, total: number) {
  assert.deepEqual(this.body.page, { page, pageSize, total })
})

Then('the field {string} is rejected with {string}', function (this: ContractWorld, field: string, code: string) {
  const details = (this.body.details as { field: string; code: string }[]).map((d) => [d.field, d.code])
  assert.deepEqual(details, [[field, code]])
})

Then('the browsed category path is {string}', function (this: ContractWorld, expected: string) {
  assert.deepEqual((this.body.category.path as { id: number }[]).map((c) => String(c.id)), split(expected))
})

Then('the sub-categories are {string}', function (this: ContractWorld, expected: string) {
  const children = this.body.category.children as { id: number; isLeaf: boolean }[]
  assert.deepEqual(children.map((c) => `${c.id}:${c.isLeaf ? 'leaf' : 'more'}`), split(expected))
})

Then(
  'the result {string} costs {int} to {int} VND from shop {string}',
  function (this: ContractWorld, title: string, min: number, max: number, shop: string) {
    const item = (this.body.items as any[]).find((i) => i.title === title)
    assert.ok(item, `no result ${title}`)
    assert.deepEqual(item.price, { min: { amount: min, currency: 'VND' }, max: { amount: max, currency: 'VND' } })
    assert.equal(item.shop.name, shop)
  },
)

Then('the top categories are {string}', function (this: ContractWorld, expected: string) {
  assert.deepEqual((this.body.items as { id: number }[]).map((c) => String(c.id)), split(expected))
})

Then('the top category {int} has the image {string}', function (this: ContractWorld, id: number, url: string) {
  assert.equal((this.body.items as { id: number; imageUrl: string | null }[]).find((c) => c.id === id)!.imageUrl, url)
})

Then('the top category {int} has a null image', function (this: ContractWorld, id: number) {
  assert.equal((this.body.items as { id: number; imageUrl: string | null }[]).find((c) => c.id === id)!.imageUrl, null)
})
