import { createHiveI18n } from '@hivespace/core'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { createPinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createMemoryHistory, createRouter, type Router } from 'vue-router'

import ShopRoute from '../app/ShopRoute.vue'
import { messages } from '../locales'

const vnd = (amount: number) => ({ amount, currency: 'VND' })
const SHOP = '0198a1b2-0000-7000-8000-000000000001'
const shop = (over: Record<string, unknown> = {}) => ({
  shopId: SHOP,
  name: 'Tiệm Bánh An',
  description: 'Bánh mì nóng\nmỗi sáng',
  sellerType: 'individual',
  province: { code: '79', name: { vi: 'TP Hồ Chí Minh', en: 'Ho Chi Minh City' } },
  joinedAt: '2026-11-15T00:00:00Z',
  ...over,
})
const item = (n: number, over: Record<string, unknown> = {}) => ({
  productId: `p${n}`,
  title: `Bánh ${n}`,
  shop: { id: SHOP, name: 'Tiệm Bánh An' },
  price: { min: vnd(50000), max: vnd(50000) },
  soldOut: false,
  ...over,
})
const results = (items: unknown[], page = 1, total = items.length) => ({ items, page: { page, pageSize: 20, total } })

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const failure = (status: number, code: string) => json(status, { code, message: code })

let profile: (id: string) => Response
let search: (params: URLSearchParams) => Response
let requests: URL[]
let wrapper: VueWrapper | undefined

beforeEach(() => {
  requests = []
  profile = () => json(200, shop())
  search = () => json(200, results([item(1), item(2)], 1, 2))
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const url = new URL((input as Request).url)
    requests.push(url)
    if (url.pathname === '/v1/search') return search(url.searchParams)
    return profile(url.pathname.split('/').pop()!)
  })
})
afterEach(() => {
  wrapper?.unmount()
  wrapper = undefined
  vi.restoreAllMocks()
  document.body.innerHTML = ''
})

const searches = () => requests.filter((url) => url.pathname === '/v1/search')
const lastSearch = () => searches()[searches().length - 1]!

async function open(path = `/shops/${SHOP}`, locale: 'vi' | 'en' = 'vi') {
  const i18n = createHiveI18n(messages)
  i18n.global.locale.value = locale as never
  const blank = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: blank },
      { path: '/products/:productId', name: 'product', component: blank },
      { path: '/shops/:shopId', name: 'shop', component: ShopRoute },
    ],
  })
  await router.push(path)
  const root = mount(ShopRoute, { global: { plugins: [i18n, router, createPinia()] }, attachTo: document.body })
  wrapper = root
  await flushPromises()
  return { page: root, router }
}

const cards = (page: VueWrapper) => page.findAll('[data-testid="product-card"]')
const header = (page: VueWrapper) => page.find('[data-testid="shop-header"]')
const button = (page: VueWrapper, label: string) => page.findAll('button').find((b) => b.text() === label)!
const select = (page: VueWrapper) => page.find('select')
const goes = (router: Router) => router.currentRoute.value.fullPath

describe('shop page (SCR-STF-004)', () => {
  it('AC-011-1.1: shows the name, seller type, description, province, date and the count from the list', async () => {
    const { page } = await open()

    expect(page.find('h1').text()).toBe('Tiệm Bánh An')
    expect(header(page).text()).toContain('Cá nhân')
    expect(header(page).text()).toContain('TP Hồ Chí Minh')
    expect(header(page).text()).toContain('2 sản phẩm')
    expect(header(page).text()).toContain('Bánh mì nóng')
    expect(requests.some((url) => url.pathname === `/v1/shops/${SHOP}`)).toBe(true)
    expect(document.title).toBe('Tiệm Bánh An | HiveSpace')
  })

  it('AC-011-1.2: the joined month follows Vietnam time and the language', async () => {
    const { page } = await open()
    expect(page.find('[data-testid="shop-joined"]').text()).toBe('Tham gia tháng 11, 2026')
    page.unmount()

    profile = () => json(200, shop({ joinedAt: '2026-11-30T18:00:00Z' }))
    const december = await open(`/shops/${SHOP}`, 'en')
    expect(december.page.find('[data-testid="shop-joined"]').text()).toBe('Joined December 2026')
  })

  it('AC-011-1.3: the logo is the first letter of the name and the cover is a plain brand band', async () => {
    const { page } = await open()

    expect(page.find('[data-testid="shop-logo"]').text()).toBe('T')
    expect(page.find('[data-testid="shop-logo"]').attributes('aria-hidden')).toBe('true')
    const band = page.find('[data-testid="shop-band"]')
    expect(band.classes()).toContain('bg-brand-500')
    expect(band.text()).toBe('')
    expect(band.find('img').exists()).toBe(false)
  })

  it('AC-011-1.4, 1.10: a missing description and a missing province are left out entirely', async () => {
    profile = () => json(200, shop({ description: null, province: null }))
    const { page } = await open()

    expect(page.find('[data-testid="shop-description"]').exists()).toBe(false)
    expect(page.find('[data-testid="shop-province"]').exists()).toBe(false)
    expect(header(page).text()).not.toContain('Địa điểm')
  })

  it('AC-011-1.5: the description is text with its line breaks kept, never HTML', async () => {
    profile = () => json(200, shop({ description: 'Dòng 1\n<b>giảm giá</b>' }))
    const { page } = await open()

    const description = page.find('[data-testid="shop-description"]')
    expect(description.text()).toBe('Dòng 1\n<b>giảm giá</b>')
    expect(description.find('b').exists()).toBe(false)
    expect(description.classes()).toContain('whitespace-pre-line')
  })

  it('AC-011-1.7, 1.9: labels, seller type and province follow the language; the name and description do not', async () => {
    profile = () => json(200, shop({ sellerType: 'business' }))
    const { page } = await open(`/shops/${SHOP}`, 'en')

    expect(header(page).text()).toContain('Business seller')
    expect(header(page).text()).toContain('Ho Chi Minh City')
    expect(header(page).text()).toContain('Location: ')
    expect(header(page).text()).toContain('2 products')
    expect(header(page).text()).toContain('Joined November 2026')
    expect(page.find('h1').text()).toBe('Tiệm Bánh An')
    expect(page.find('[data-testid="shop-description"]').text()).toBe('Bánh mì nóng\nmỗi sáng')
    expect(page.find('h2').text()).toBe('Products')
  })

  it('AC-011-1.8: an unknown shop says it is not available, with a link home and no product list', async () => {
    profile = () => failure(404, 'common.not_found')
    const { page } = await open()

    expect(page.find('h1').text()).toBe('Cửa hàng này hiện không có sẵn')
    expect(page.text()).toContain('Đường dẫn có thể không đúng.')
    expect(page.find('a[href="/"]').exists()).toBe(true)
    expect(header(page).exists()).toBe(false)
    expect(cards(page)).toHaveLength(0)
    expect(page.text()).not.toContain('Sản phẩm')
    expect(document.title).toBe('HiveSpace')
  })

  it('AC-011-2.4: a card shows the title and price, links to the product and has no shop link', async () => {
    const { page } = await open()

    const [first] = cards(page)
    expect(first!.find('a').attributes('href')).toBe('/products/p1')
    expect(first!.text().replace(/\s/g, ' ')).toContain('50.000 ₫')
    expect(first!.text()).toContain('Chưa có đánh giá')
    expect(first!.findAll('a')).toHaveLength(1)
    expect(first!.text()).not.toContain('Tiệm Bánh An')
  })

  it('AC-011-2.5: a sold-out product keeps its place with the badge', async () => {
    search = () => json(200, results([item(1, { soldOut: true }), item(2)], 1, 2))
    const { page } = await open()

    expect(cards(page)[0]!.text()).toContain('Hết hàng')
    expect(cards(page)[1]!.text()).not.toContain('Hết hàng')
  })

  it('AC-011-2.2: "Load more" appends the next page and the shown count follows', async () => {
    search = (params) =>
      params.get('page') === '2'
        ? json(200, results([item(21)], 2, 21))
        : json(200, results(Array.from({ length: 20 }, (_, i) => item(i + 1)), 1, 21))
    const { page } = await open()

    expect(cards(page)).toHaveLength(20)
    expect(page.text()).toContain('Đang hiển thị 20 / 21 sản phẩm')

    await button(page, 'Xem thêm').trigger('click')
    await flushPromises()

    expect(cards(page)).toHaveLength(21)
    expect(lastSearch().searchParams.get('page')).toBe('2')
    expect(lastSearch().searchParams.get('shopId')).toBe(SHOP)
    expect(button(page, 'Xem thêm')).toBeUndefined()
  })

  it('AC-011-2.3, 2.7: the control sends each order, "newest" is the default and leaves no parameter', async () => {
    const { page, router } = await open()
    expect(lastSearch().searchParams.get('sort')).toBeNull()

    await select(page).setValue('price_asc')
    await flushPromises()
    expect(goes(router)).toBe(`/shops/${SHOP}?sort=price_asc`)
    expect(lastSearch().searchParams.get('sort')).toBe('price_asc')

    await select(page).setValue('price_desc')
    await flushPromises()
    expect(lastSearch().searchParams.get('sort')).toBe('price_desc')

    await select(page).setValue('newest')
    await flushPromises()
    expect(goes(router)).toBe(`/shops/${SHOP}`)
    expect(lastSearch().searchParams.get('sort')).toBeNull()
  })

  it('AC-011-2.7: a link with a sort opens sorted; an unknown value is dropped; the page number and shop id are not in the URL', async () => {
    const sorted = await open(`/shops/${SHOP}?sort=price_desc`)
    expect(select(sorted.page).element.value).toBe('price_desc')
    expect(searches()[0]!.searchParams.get('sort')).toBe('price_desc')
    expect(searches()[0]!.searchParams.get('page')).toBe('1')
    sorted.page.unmount()

    const unknown = await open(`/shops/${SHOP}?sort=popular`)
    expect(goes(unknown.router)).toBe(`/shops/${SHOP}`)
    expect(select(unknown.page).element.value).toBe('newest')
    expect(goes(unknown.router)).not.toContain('page=')
    expect(goes(unknown.router)).not.toContain('shopId')
  })

  it('AC-011-2.6: a shop without products shows 0, the message and no sort control', async () => {
    search = () => json(200, results([], 1, 0))
    const { page, router } = await open()

    expect(header(page).text()).toContain('0 sản phẩm')
    expect(page.find('[data-testid="shop-empty"]').text()).toContain('Cửa hàng chưa có sản phẩm nào')
    expect(page.find('[data-testid="shop-empty"]').text()).toContain('Bạn quay lại sau nhé.')
    expect(select(page).exists()).toBe(false)

    await button(page, 'Về trang chủ').trigger('click')
    await flushPromises()
    expect(goes(router)).toBe('/')
  })

  it('§5.4 failure 1: a failed profile replaces the page with an error and Retry loads it again', async () => {
    profile = () => failure(500, 'common.internal')
    const { page } = await open()

    expect(page.text()).toContain('Chưa tải được cửa hàng')
    expect(header(page).exists()).toBe(false)
    expect(cards(page)).toHaveLength(0)

    profile = () => json(200, shop())
    await button(page, 'Thử lại').trigger('click')
    await flushPromises()

    expect(page.find('h1').text()).toBe('Tiệm Bánh An')
    expect(cards(page)).toHaveLength(2)
  })

  it('§5.4 failure 2: failed products keep the header without a count, with an error and Retry for the list only', async () => {
    search = () => failure(503, 'common.dependency_unavailable')
    const { page } = await open()

    expect(page.find('h1').text()).toBe('Tiệm Bánh An')
    expect(page.find('[data-testid="shop-count"]').exists()).toBe(false)
    expect(page.text()).toContain('Không tải được sản phẩm.')
    expect(select(page).exists()).toBe(false)
    const profileCalls = requests.filter((url) => url.pathname === `/v1/shops/${SHOP}`).length

    search = () => json(200, results([item(1)], 1, 1))
    await button(page, 'Thử lại').trigger('click')
    await flushPromises()

    expect(cards(page)).toHaveLength(1)
    expect(header(page).text()).toContain('1 sản phẩm')
    expect(requests.filter((url) => url.pathname === `/v1/shops/${SHOP}`)).toHaveLength(profileCalls)
  })

  it('loading: the header and the products load at once, each with its own placeholder', async () => {
    let release: (value: Response) => void = () => undefined
    profile = () => json(200, shop())
    search = () => json(200, results([item(1)]))
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const url = new URL((input as Request).url)
      requests.push(url)
      if (url.pathname === '/v1/search') return new Promise<Response>((resolve) => (release = resolve))
      return profile(url.pathname.split('/').pop()!)
    })
    const { page } = await open()

    expect(page.find('h1').text()).toBe('Tiệm Bánh An')
    expect(page.findAll('[data-testid="skeleton-card"]')).toHaveLength(12)
    expect(page.find('[data-testid="shop-count"]').text()).toBe('')

    release(json(200, results([item(1)])))
    await flushPromises()
    expect(cards(page)).toHaveLength(1)
  })

  it('a new shop id in the same route loads both parts again and drops the old shop', async () => {
    const { page, router } = await open()
    profile = (id) => json(200, shop({ shopId: id, name: 'Tiệm Mới' }))

    await router.push('/shops/0198a1b2-0000-7000-8000-000000000002')
    await flushPromises()

    expect(page.find('h1').text()).toBe('Tiệm Mới')
    expect(lastSearch().searchParams.get('shopId')).toBe('0198a1b2-0000-7000-8000-000000000002')
  })
})
