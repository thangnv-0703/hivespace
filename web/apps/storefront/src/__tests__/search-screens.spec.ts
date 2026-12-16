import { createHiveI18n } from '@hivespace/core'
import { ModalHost } from '@hivespace/ui'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { createPinia } from 'pinia'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { createMemoryHistory, createRouter, RouterView, type Router } from 'vue-router'

import HomeRoute from '../app/HomeRoute.vue'
import { CategoryStrip, HeaderSearch, SearchResultsPage } from '../features/search'
import { messages } from '../locales'

const vnd = (amount: number) => ({ amount, currency: 'VND' })
const text = (vi: string, en: string) => ({ vi, en })

const item = (n: number, over: Record<string, unknown> = {}) => ({
  productId: `p${n}`,
  title: `Áo khoác ${n}`,
  shop: { id: `s${n}`, name: 'Tiệm Áo' },
  price: { min: vnd(150000), max: vnd(150000) },
  soldOut: false,
  ...over,
})
const results = (items: unknown[], over: Record<string, unknown> = {}, page = 1, total = items.length) => ({
  items,
  page: { page, pageSize: 20, total },
  ...over,
})
const jackets = {
  id: 11,
  name: text('Áo', 'Tops'),
  path: [{ id: 1, name: text('Thời trang', 'Fashion') }],
  children: [
    { id: 111, name: text('Áo khoác', 'Jackets'), isLeaf: false },
    { id: 112, name: text('Áo thun', 'T-shirts'), isLeaf: true },
  ],
}
const leaf = { ...jackets, id: 112, name: text('Áo thun', 'T-shirts'), children: [] }
const top = [
  { id: 1, name: text('Thời trang', 'Fashion'), imageUrl: 'https://img.test/1.jpg' },
  { id: 2, name: text('Điện tử', 'Electronics'), imageUrl: null },
  { id: 3, name: text('Sách', 'Books'), imageUrl: null },
]

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } })
const failure = (status: number, code: string) => json(status, { code, message: code })

let search: (params: URLSearchParams) => Response
let topCategories: () => Response
let childCategories: () => Response
let requests: URL[]
let wrapper: VueWrapper | undefined

beforeEach(() => {
  localStorage.clear()
  requests = []
  search = () => json(200, results([item(1)]))
  topCategories = () => json(200, { items: top })
  childCategories = () => json(200, { items: [{ id: 1111, name: text('Áo khoác gió', 'Windbreakers'), isLeaf: true }] })
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
    const url = new URL((input as Request).url)
    requests.push(url)
    if (url.pathname === '/v1/search/categories/top') return topCategories()
    if (url.pathname === '/v1/categories') return childCategories()
    return search(url.searchParams)
  })
})
afterEach(() => {
  wrapper?.unmount()
  wrapper = undefined
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
})

const searches = () => requests.filter((url) => url.pathname === '/v1/search')

async function open(component: object, path = '/', locale: 'vi' | 'en' = 'vi') {
  const i18n = createHiveI18n(messages)
  i18n.global.locale.value = locale as never
  const page = { render: () => null }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: page },
      { path: '/search', name: 'search', component: page },
      { path: '/categories/:categoryId', name: 'category', component: page },
      { path: '/products/:productId', name: 'product', component: page },
    ],
  })
  await router.push(path)
  const Shell = defineComponent({ render: () => h('div', [h(component), h(ModalHost)]) })
  wrapper = mount(Shell, { global: { plugins: [i18n, router, createPinia()], components: { RouterView } }, attachTo: document.body })
  await flushPromises()
  return { page: wrapper, router }
}

const openResults = (path: string, locale: 'vi' | 'en' = 'vi') => open(SearchResultsPage, path, locale)
const cards = (page: VueWrapper) => page.findAll('[data-testid="product-card"]')
const button = (page: VueWrapper, label: string) => page.findAll('button').find((b) => b.text() === label)!
const crumbs = (page: VueWrapper) => page.find('nav[aria-label="Breadcrumb"]').findAll('li').map((li) => li.text())
const goes = (router: Router) => router.currentRoute.value.fullPath

describe('home (SCR-STF-001)', () => {
  it('AC-018-1.1: shows the banner, then the category grid, then the newest feed', async () => {
    const { page } = await open(HomeRoute)

    expect(page.findAll('h1, h2').map((heading) => heading.text())).toEqual(['Mua sắm dễ dàng trên HiveSpace', 'Danh mục', 'Sản phẩm mới'])
    expect(page.findAll('[data-testid="category-tile"]')).toHaveLength(3)
    expect(cards(page)).toHaveLength(1)
    expect(searches()[0]!.searchParams.get('sort')).toBe('newest')
  })

  it('AC-018-1.2, 1.7, TAC-018-5: a tile has its image or a placeholder, also when the image fails, and links to its category', async () => {
    const { page } = await open(HomeRoute)
    const tiles = page.findAll('[data-testid="category-tile"]')

    expect(tiles[0]!.find('img').attributes('src')).toBe('https://img.test/1.jpg')
    expect(tiles[1]!.find('[data-testid="category-placeholder"]').exists()).toBe(true)
    expect(tiles[0]!.find('a').attributes('href')).toBe('/categories/1')

    await tiles[0]!.find('img').trigger('error')

    expect(tiles[0]!.find('img').exists()).toBe(false)
    expect(tiles[0]!.find('[data-testid="category-placeholder"]').exists()).toBe(true)
    expect(tiles[0]!.text()).toBe('Thời trang')
  })

  it('AC-018-1.3: names and banner follow the language; titles and shop names stay as written', async () => {
    const { page } = await open(HomeRoute, '/', 'en')

    expect(page.find('h1').text()).toBe('Shopping made easy on HiveSpace')
    expect(page.findAll('[data-testid="category-tile"]')[0]!.text()).toBe('Fashion')
    expect(cards(page)[0]!.text()).toContain('Áo khoác 1')
    expect(cards(page)[0]!.text()).toContain('Tiệm Áo')
  })

  it('AC-018-1.4: "Load more" appends the next page without repeating a product', async () => {
    search = (params) =>
      params.get('page') === '2' ? json(200, results([item(2), item(3)], {}, 2, 22)) : json(200, results([item(1), item(2)], {}, 1, 22))
    const { page } = await open(HomeRoute)

    await button(page, 'Xem thêm').trigger('click')
    await flushPromises()

    expect(cards(page).map((c) => c.find('.line-clamp-2').text())).toEqual(['Áo khoác 1', 'Áo khoác 2', 'Áo khoác 3'])
    expect(button(page, 'Xem thêm')).toBeUndefined()
  })

  it('AC-018-1.5: with no products the banner and grid show, and the feed says so', async () => {
    search = () => json(200, results([]))
    const { page } = await open(HomeRoute)

    expect(page.find('h1').exists()).toBe(true)
    expect(page.findAll('[data-testid="category-tile"]')).toHaveLength(3)
    expect(page.find('[data-testid="feed-empty"]').text()).toContain('Chưa có sản phẩm nào')
  })

  it('AC-018-1.6: the banner button scrolls to the category grid and focuses its heading', async () => {
    const scrolled = vi.fn<() => void>()
    Element.prototype.scrollIntoView = scrolled
    const { page } = await open(HomeRoute)

    await button(page, 'Xem danh mục').trigger('click')

    expect(scrolled.mock.contexts[0]).toBe(document.getElementById('categories'))
    expect(document.activeElement?.textContent).toBe('Danh mục')
  })
})

describe('results (SCR-STF-002)', () => {
  it('AC-018-2.8: a keyword search has the keyword trail and no category list', async () => {
    const { page } = await openResults('/search?q=ao%20khoac')

    expect(crumbs(page)).toEqual(['Trang chủ', 'Tìm kiếm "ao khoac"'])
    expect(page.find('h1').text()).toBe('Kết quả cho "ao khoac"')
    expect(page.find('[data-testid="category-tree"]').exists()).toBe(false)
    expect(page.find('[data-testid="subcategory-chips"]').exists()).toBe(false)
    expect(page.findAll('option').map((o) => o.text())[0]).toBe('Liên quan nhất')
    expect(searches()[0]!.searchParams.get('q')).toBe('ao khoac')
  })

  it('AC-018-3.2, 3.3, 3.4: browse shows the category path, the sub-categories and no relevance sort', async () => {
    search = () => json(200, results([item(1)], { category: jackets }))
    const { page } = await openResults('/categories/11')

    expect(crumbs(page)).toEqual(['Trang chủ', 'Thời trang', 'Áo'])
    const links = page.find('nav[aria-label="Breadcrumb"]').findAll('a').map((a) => a.attributes('href'))
    expect(links).toEqual(['/', '/categories/1'])
    expect(page.find('h1').text()).toBe('Áo')
    const chips = page.find('[data-testid="subcategory-chips"]').findAll('a')
    expect(chips.map((a) => [a.text(), a.attributes('href')])).toEqual([
      ['Áo khoác', '/categories/111'],
      ['Áo thun', '/categories/112'],
    ])
    expect(page.findAll('option').map((o) => o.text())).toEqual(['Mới nhất', 'Giá thấp đến cao', 'Giá cao đến thấp'])
  })

  it('AC-018-3.5: the left list holds the sub-categories and opens deeper levels on demand', async () => {
    search = () => json(200, results([item(1)], { category: jackets }))
    const { page } = await openResults('/categories/11')
    const tree = page.find('[data-testid="category-tree"]')

    expect(tree.findAll('a').map((a) => a.text())).toEqual(['Áo khoác', 'Áo thun'])
    expect(tree.findAll('button')).toHaveLength(1)
    expect(requests.some((url) => url.pathname === '/v1/categories')).toBe(false)

    await tree.find('button[aria-label="Mở Áo khoác"]').trigger('click')
    await flushPromises()

    expect(tree.findAll('a').map((a) => a.text())).toEqual(['Áo khoác', 'Áo khoác gió', 'Áo thun'])
    expect(requests.find((url) => url.pathname === '/v1/categories')!.searchParams.get('parentId')).toBe('111')
  })

  it('AC-018-3.5: a sub-category that fails to load offers a retry', async () => {
    search = () => json(200, results([item(1)], { category: jackets }))
    childCategories = () => failure(503, 'common.dependency_unavailable')
    const { page } = await openResults('/categories/11')
    const tree = page.find('[data-testid="category-tree"]')

    await tree.find('button').trigger('click')
    await flushPromises()
    expect(tree.text()).toContain('Không tải được.')

    childCategories = () => json(200, { items: [{ id: 1111, name: text('Áo khoác gió', 'Windbreakers'), isLeaf: true }] })
    await tree.findAll('button').find((b) => b.text() === 'Thử lại')!.trigger('click')
    await flushPromises()
    expect(tree.text()).toContain('Áo khoác gió')
  })

  it('AC-018-3.5 (BR-018-18): a leaf has no panel, no filter button and no chips', async () => {
    search = () => json(200, results([item(1)], { category: leaf }))
    const { page } = await openResults('/categories/112')

    expect(page.find('aside').exists()).toBe(false)
    expect(page.find('[data-testid="open-filters"]').exists()).toBe(false)
    expect(page.find('[data-testid="subcategory-chips"]').exists()).toBe(false)
  })

  it('AC-018-3.6: choosing a sub-category opens it, keeping price and sort', async () => {
    search = () => json(200, results([item(1)], { category: jackets }))
    const { page, router } = await openResults('/categories/11?maxPrice=300000&sort=price_asc')

    await page.find('[data-testid="category-tree"] a').trigger('click')
    await flushPromises()

    expect(goes(router)).toBe('/categories/111?maxPrice=300000&sort=price_asc')
    expect(searches().slice(-1)[0]!.searchParams.get('categoryId')).toBe('111')
  })

  it('AC-018-3.6: a category at a deeper level of the left list opens it too, keeping price and sort', async () => {
    // Acceptance correction: the criterion says "at any level"; the case above presses only the first level.
    search = () => json(200, results([item(1)], { category: jackets }))
    const { page, router } = await openResults('/categories/11?maxPrice=300000&sort=price_asc')
    const tree = page.find('[data-testid="category-tree"]')

    await tree.find('button[aria-label="Mở Áo khoác"]').trigger('click')
    await flushPromises()
    await tree.findAll('a').find((a) => a.text() === 'Áo khoác gió')!.trigger('click')
    await flushPromises()

    expect(goes(router)).toBe('/categories/1111?maxPrice=300000&sort=price_asc')
    expect(searches().slice(-1)[0]!.searchParams.get('categoryId')).toBe('1111')
  })

  it('AC-018-3.7: on a phone the price filter is in the "Filters" panel', async () => {
    search = () => json(200, results([item(1)], { category: jackets }))
    const { page, router } = await openResults('/categories/11')

    await page.find('[data-testid="open-filters"]').trigger('click')
    await flushPromises()
    const sheet = page.find('dialog')
    expect(sheet.find('h2').text()).toBe('Bộ lọc')
    await sheet.find('input[name="maxPrice"]').setValue('200000')
    await sheet.findAll('button').find((b) => b.text() === 'Áp dụng')!.trigger('click')
    await flushPromises()

    expect(page.find('dialog').exists()).toBe(false)
    expect(goes(router)).toBe('/categories/11?maxPrice=200000')
    expect(page.find('[data-testid="open-filters"]').text()).toBe('Bộ lọc (1)')
  })

  it('AC-018-4.6: a minimum above the maximum shows the message and keeps the results', async () => {
    const { page, router } = await openResults('/search?q=ao')
    const before = searches().length

    await page.find('input[name="minPrice"]').setValue('300000')
    await page.find('input[name="maxPrice"]').setValue('200000')
    await page.find('aside form').trigger('submit')
    await flushPromises()

    expect(page.find('[role="alert"]').text()).toBe('Giá tối thiểu phải nhỏ hơn hoặc bằng giá tối đa.')
    expect(searches()).toHaveLength(before)
    expect(goes(router)).toBe('/search?q=ao')
    expect(cards(page)).toHaveLength(1)
  })

  it('applies a price to the URL and removes it with its chip', async () => {
    const { page, router } = await openResults('/search?q=ao')

    await page.find('input[name="maxPrice"]').setValue('200000')
    await page.find('aside form').trigger('submit')
    await flushPromises()
    expect(goes(router)).toBe('/search?q=ao&maxPrice=200000')
    expect(searches().slice(-1)[0]!.searchParams.get('currency')).toBe('VND')

    await page.find('button[aria-label^="Bỏ lọc"]').trigger('click')
    await flushPromises()
    expect(goes(router)).toBe('/search?q=ao')
  })

  it('replaces a hand-edited URL with what the page can show', async () => {
    const { router } = await openResults('/search?q=%20&sort=relevance&minPrice=9&maxPrice=1&page=4')

    expect(goes(router)).toBe('/search')
    expect(searches()).toHaveLength(1)
  })

  it('AC-018-5.1, 5.2, 5.3, 5.4: a card shows placeholder, price or range, no reviews, shop and sold out, and links to the product', async () => {
    search = () => json(200, results([item(1), item(2, { price: { min: vnd(150000), max: vnd(350000) }, soldOut: true, shop: { id: 's', name: null } })]))
    const { page } = await openResults('/search')
    const [single, range] = cards(page)
    const plain = (card: typeof single) => card!.text().replace(/\s+/g, ' ')

    expect(single!.find('a').attributes('href')).toBe('/products/p1')
    expect(single!.find('svg').exists()).toBe(true)
    expect(plain(single)).toContain('150.000 ₫')
    expect(plain(single)).not.toContain('–')
    expect(plain(single)).toContain('Chưa có đánh giá')
    expect(plain(single)).toContain('Tiệm Áo')
    expect(plain(single)).not.toContain('Hết hàng')
    expect(plain(range)).toContain('150.000 ₫ – 350.000 ₫')
    expect(plain(range)).toContain('Hết hàng')
  })

  it('AC-011-3.2: the shop name on a card opens the shop; without a name it is no link', async () => {
    search = () => json(200, results([item(1), item(2, { shop: { id: 's2', name: null } })]))
    const { page } = await openResults('/search')
    const [named, unnamed] = cards(page)

    const shopLink = named!.findAll('a').find((link) => link.text().includes('Tiệm Áo'))!
    expect(shopLink.attributes('href')).toBe('/shops/s1')
    expect(shopLink.attributes('aria-label')).toBe('Cửa hàng Tiệm Áo')
    expect(unnamed!.findAll('a')).toHaveLength(1)
  })

  it('AC-011-3.3: the title link covers the card and opens the product, and no link holds another link', async () => {
    const { page } = await openResults('/search')
    const [card] = cards(page)

    const title = card!.findAll('a').find((link) => link.text().includes('Áo khoác 1'))!
    expect(title.attributes('href')).toBe('/products/p1')
    expect(title.classes()).toContain('after:absolute')
    expect(title.classes()).toContain('after:inset-0')
    expect(card!.classes()).toContain('relative')
    expect(card!.findAll('a')).toHaveLength(2)
    expect(card!.element.querySelectorAll('a a')).toHaveLength(0)
    expect(card!.element.tagName).toBe('DIV')
  })

  it('AC-018-6.1, 3.8: no matches says so and suggests broadening', async () => {
    search = () => json(200, results([]))
    const { page, router } = await openResults('/search?q=zzz&maxPrice=1')

    expect(page.find('[data-testid="no-results"]').text()).toContain('Không tìm thấy sản phẩm phù hợp')
    expect(page.find('[data-testid="no-results"]').text()).toContain('Thử từ khóa ngắn hơn')
    expect(page.find('[data-testid="result-count"]').text()).toBe('0 sản phẩm')

    await button(page, 'Xóa bộ lọc giá').trigger('click')
    await flushPromises()
    expect(goes(router)).toBe('/search?q=zzz')
  })

  it('shows "category not found" for an unknown or malformed category', async () => {
    search = () => failure(404, 'common.not_found')
    const { page } = await openResults('/categories/999')
    expect(page.find('h1').text()).toBe('Không tìm thấy danh mục')

    wrapper!.unmount()
    const before = searches().length
    const bad = await openResults('/categories/abc')
    expect(bad.page.find('h1').text()).toBe('Không tìm thấy danh mục')
    expect(searches()).toHaveLength(before)
  })

  it('offers a retry when the results cannot be loaded', async () => {
    search = () => failure(503, 'common.dependency_unavailable')
    const { page } = await openResults('/search?q=ao')
    expect(page.find('[role="alert"]').text()).toContain('Không tải được kết quả')

    search = () => json(200, results([item(1)]))
    await button(page, 'Thử lại').trigger('click')
    await flushPromises()
    expect(cards(page)).toHaveLength(1)
  })
})

describe('storefront shell', () => {
  /** Each item is 100 px wide; the row is `width` px. jsdom does no layout. */
  function layout(width: () => number) {
    let resized = () => {}
    vi.stubGlobal(
      'ResizeObserver',
      class {
        constructor(callback: () => void) {
          resized = callback
        }
        observe() {}
        disconnect() {}
      },
    )
    vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
      const index = this.tagName === 'A' ? Array.from(this.parentElement!.children).indexOf(this) : -1
      return { right: index < 0 ? width() : (index + 1) * 100 } as DOMRect
    })
    return () => resized()
  }

  const visible = (page: VueWrapper) =>
    page.findAll('[data-testid="category-strip"] a').filter((a) => !(a.element as HTMLElement).hidden).map((a) => a.text())

  it('AC-018-8.1, 8.2: the strip is one line that hides what does not fit, and fewer fit when narrower', async () => {
    let width = 250
    const resize = layout(() => width)
    const { page } = await open(CategoryStrip)
    await flushPromises()

    expect(visible(page)).toEqual(['Thời trang', 'Điện tử'])
    expect(page.find('[data-testid="category-strip"] nav div').classes()).toEqual(expect.arrayContaining(['flex-nowrap', 'overflow-hidden', 'h-11']))

    width = 150
    resize()
    expect(visible(page)).toEqual(['Thời trang'])
    width = 600
    resize()
    expect(visible(page)).toEqual(['Thời trang', 'Điện tử', 'Sách'])
  })

  it('AC-018-8.3: a strip item opens its category', async () => {
    const { page, router } = await open(CategoryStrip)

    await page.findAll('[data-testid="category-strip"] a')[1]!.trigger('click')
    await flushPromises()

    expect(goes(router)).toBe('/categories/2')
  })

  it('shows a retry when the categories cannot be loaded', async () => {
    topCategories = () => failure(503, 'common.dependency_unavailable')
    const { page } = await open(CategoryStrip)
    expect(page.text()).toContain('Không tải được danh mục.')

    topCategories = () => json(200, { items: top })
    await button(page, 'Thử lại').trigger('click')
    await flushPromises()
    expect(page.findAll('a')).toHaveLength(3)
  })

  it('AC-018-2.7: the search box ignores blank input and searches the trimmed text', async () => {
    const { page, router } = await open(HeaderSearch, '/')

    await page.find('input').setValue('   ')
    await page.find('form').trigger('submit')
    await flushPromises()
    expect(goes(router)).toBe('/')
    expect(requests).toHaveLength(0)

    await page.find('input').setValue('  áo khoác ')
    await page.find('form').trigger('submit')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ q: 'áo khoác' })
    expect(page.find('input').element.value).toBe('áo khoác')
  })
})
