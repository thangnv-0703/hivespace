import { createHiveI18n } from '@hivespace/core'
import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter } from 'vue-router'

import { ProductPage } from '../features/catalog'
import { messages } from '../locales'

const vnd = (amount: number) => ({ amount, currency: 'VND' })
const product = {
  productId: 'p1',
  title: 'Áo thun cotton cổ tròn',
  description: 'Dòng một\n<b>giảm giá</b>',
  category: { id: 1, name: { vi: 'Thời trang', en: 'Fashion' } },
  attributes: [{ attributeId: 1, name: { vi: 'Xuất xứ', en: 'Origin' }, values: [{ vi: 'Việt Nam', en: 'Vietnam' }] }],
  options: [{ name: 'Màu', values: ['Đỏ', 'Xanh'] }],
  variants: [
    { variantId: 'red', optionValues: ['Đỏ'], price: vnd(150000) },
    { variantId: 'blue', optionValues: ['Xanh'], price: vnd(180000) },
  ],
  priceRange: { min: vnd(150000), max: vnd(180000) },
  shop: { id: 'shop-1', name: 'Tiệm Bánh An', sellerType: 'individual' },
  returnWindowDays: 7,
}

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const failure = (status: number, code: string) => json(status, { code, message: code })
const items = (...states: [string, string, (number | null)?][]) =>
  json(200, { items: states.map(([variantId, state, remaining]) => ({ variantId, state, remaining: remaining ?? null })) })

let details: () => Response
let availability: () => Response

beforeEach(() => {
  localStorage.clear()
  details = () => json(200, product)
  availability = () => items(['red', 'in_stock'], ['blue', 'low_stock', 3])
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) =>
    new URL((input as Request).url).pathname.endsWith('/availability') ? availability() : details(),
  )
})
afterEach(() => {
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

async function open(locale: 'vi' | 'en' = 'vi') {
  const i18n = createHiveI18n(messages)
  i18n.global.locale.value = locale as never
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [{ path: '/products/:productId', component: ProductPage }],
  })
  await router.push('/products/p1')
  const page = mount(ProductPage, { global: { plugins: [i18n, router] }, attachTo: document.body })
  await flushPromises()
  return page
}

type Page = Awaited<ReturnType<typeof open>>
const chip = (page: Page, value: string) => page.findAll('button[aria-pressed]').find((b) => b.text().startsWith(value))!
const price = (page: Page) => page.find('[data-testid="price"]').text().replace(/\s/g, ' ')
const badge = (page: Page) => page.find('[data-testid="availability"]')

describe('product page (SCR-STF-003)', () => {
  it('AC-011-3.1: the shop card is one link to the shop page', async () => {
    const page = await open('vi')

    const card = page.get('[data-testid="shop-card"]')
    const links = card.findAll('a')
    expect(links).toHaveLength(1)
    expect(links[0]!.attributes('href')).toBe('/shops/shop-1')
    expect(links[0]!.text()).toBe('Tiệm Bánh An')
    expect(links[0]!.classes()).toContain('after:inset-0')
    expect(card.text()).toContain('Cá nhân')
  })

  it('AC-015-1.3: labels and seller type follow the language, seller text stays as written', async () => {
    const vi_ = await open('vi')
    expect(vi_.text()).toContain('Thời trang')
    expect(vi_.text()).toContain('Xuất xứ')
    expect(vi_.text()).toContain('Việt Nam')
    expect(vi_.text()).toContain('Cá nhân')
    const en = await open('en')
    expect(en.text()).toContain('Fashion')
    expect(en.text()).toContain('Origin')
    expect(en.text()).toContain('Vietnam')
    expect(en.text()).toContain('Individual seller')
    expect(en.find('h1').text()).toBe(product.title)
    expect(en.text()).toContain('Tiệm Bánh An')
  })

  it('AC-015-1.2: shows the description as text', async () => {
    const page = await open()
    const description = page.find('[data-testid="description"]')
    expect(description.text()).toContain('<b>giảm giá</b>')
    expect(description.find('b').exists()).toBe(false)
  })

  it('AC-015-1.5, 1.6, 1.7: return window, placeholder, no reviews yet, and nothing to buy with', async () => {
    const page = await open()
    expect(page.text()).toContain('Trả hàng trong 7 ngày')
    expect(page.text()).toContain('Chưa có hình ảnh')
    expect(page.text()).toContain('Chưa có đánh giá')
    expect(page.text()).not.toMatch(/Thêm vào giỏ|Mua ngay/)
    expect(page.findAll('button').map((b) => b.text())).toEqual(['Đỏ', 'Xanh'])
  })

  it('AC-015-2.5, 2.6: shows in stock, or how many are left, once the variant is chosen', async () => {
    const page = await open()
    expect(badge(page).exists()).toBe(false)
    expect(page.text()).toContain('Chọn Màu để xem giá và tình trạng hàng.')
    await chip(page, 'Đỏ').trigger('click')
    expect(badge(page).text()).toBe('Còn hàng')
    await chip(page, 'Xanh').trigger('click')
    expect(badge(page).text()).toBe('Chỉ còn 3 sản phẩm')
  })

  it('AC-015-2.7: a sold-out variant says so and stays selectable', async () => {
    availability = () => items(['red', 'sold_out'], ['blue', 'in_stock'])
    const page = await open()
    expect(chip(page, 'Đỏ').text()).toContain('hết hàng')
    expect(chip(page, 'Đỏ').attributes('disabled')).toBeUndefined()
    await chip(page, 'Đỏ').trigger('click')
    expect(badge(page).text()).toBe('Hết hàng')
    expect(price(page)).toBe('150.000 ₫')
  })

  it('AC-015-2.9: a product with every variant sold out says so before any choice', async () => {
    availability = () => items(['red', 'sold_out'], ['blue', 'sold_out'])
    const page = await open()
    expect(badge(page).text()).toBe('Hết hàng')
    expect(page.text()).toContain('Tất cả phân loại của sản phẩm này đã hết hàng.')
    expect(page.find('h1').exists()).toBe(true)
  })

  it('AC-015-2.10: formats the price for the language', async () => {
    const vi_ = await open('vi')
    expect(price(vi_)).toBe('150.000 ₫ – 180.000 ₫')
    const en = await open('en')
    expect(price(en)).toBe('₫150,000 – ₫180,000')
  })

  it('AC-015-2.1: shows a single price when every variant costs the same, and asks for a choice', async () => {
    const same = { ...product, variants: product.variants.map((v) => ({ ...v, price: vnd(150000) })), priceRange: { min: vnd(150000), max: vnd(150000) } }
    details = () => json(200, same)
    const page = await open()
    expect(price(page)).toBe('150.000 ₫')
    expect(page.findAll('button[aria-pressed="true"]')).toHaveLength(0)
    expect(page.text()).toContain('Chọn Màu để xem giá và tình trạng hàng.')
  })

  it('AC-015-2.2: with only one of two options chosen, keeps the range and claims no availability', async () => {
    details = () =>
      json(200, {
        ...product,
        options: [...product.options, { name: 'Size', values: ['M'] }],
        variants: product.variants.map((v) => ({ ...v, optionValues: [...v.optionValues, 'M'] })),
      })
    const page = await open()
    await chip(page, 'Đỏ').trigger('click')
    expect(price(page)).toBe('150.000 ₫ – 180.000 ₫')
    expect(badge(page).exists()).toBe(false)
    expect(page.text()).toContain('Chọn Size để xem giá và tình trạng hàng.')
  })

  it('AC-015-2.4: a product without options shows its price and availability at once', async () => {
    details = () =>
      json(200, { ...product, options: [], variants: [{ variantId: 'red', optionValues: [], price: vnd(150000) }], priceRange: { min: vnd(150000), max: vnd(150000) } })
    const page = await open()
    expect(price(page)).toBe('150.000 ₫')
    expect(badge(page).text()).toBe('Còn hàng')
    expect(page.findAll('button[aria-pressed]')).toHaveLength(0)
    expect(page.text()).not.toContain('để xem giá')
  })

  it('AC-015-2.11: makes no stock claim when availability fails, and Retry recovers', async () => {
    availability = () => failure(503, 'common.dependency_unavailable')
    const page = await open()
    await chip(page, 'Đỏ').trigger('click')
    expect(price(page)).toBe('150.000 ₫')
    expect(badge(page).exists()).toBe(false)
    expect(page.text()).toContain('Chưa kiểm tra được tình trạng hàng')
    expect(page.text()).not.toContain('Còn hàng')

    availability = () => items(['red', 'in_stock'], ['blue', 'in_stock'])
    await page.findAll('button').find((b) => b.text() === 'Thử lại')!.trigger('click')
    await flushPromises()
    expect(page.text()).not.toContain('Chưa kiểm tra được tình trạng hàng')
    expect(badge(page).text()).toBe('Còn hàng')
  })

  it('treats an unknown variant like a failed check, only while it is chosen', async () => {
    availability = () => items(['red', 'unknown'], ['blue', 'in_stock'])
    const page = await open()
    expect(page.text()).not.toContain('Chưa kiểm tra được tình trạng hàng')
    await chip(page, 'Đỏ').trigger('click')
    expect(page.text()).toContain('Chưa kiểm tra được tình trạng hàng')
    await chip(page, 'Xanh').trigger('click')
    expect(page.text()).not.toContain('Chưa kiểm tra được tình trạng hàng')
  })

  it.each(['details', 'availability'])('shows "not available" with a link home on a 404 from %s', async (which) => {
    if (which === 'details') details = () => failure(404, 'common.not_found')
    availability = () => failure(404, 'common.not_found')
    const page = await open()
    expect(page.text()).toContain('Sản phẩm này hiện không có sẵn')
    expect(page.find('a').attributes('href')).toBe('/')
  })

  it('offers a retry when the product cannot be loaded', async () => {
    details = () => failure(500, 'common.internal')
    const page = await open()
    expect(page.text()).toContain('Chưa tải được sản phẩm')
    details = () => json(200, product)
    await page.findAll('button').find((b) => b.text() === 'Thử lại')!.trigger('click')
    await flushPromises()
    expect(page.find('h1').text()).toBe(product.title)
  })
})
