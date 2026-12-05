import { createHiveI18n } from '@hivespace/core'
import { ModalHost } from '@hivespace/ui'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'

import { ProductEditorPage, ProductListPage, productsSessionKey, type ProductsSession } from '../features/products'
import {
  loadCategory,
  loadProduct,
  loadProducts,
  saveProduct,
  saveStatus,
  saveStock,
  type CategoryDetail,
  type ProductDetail,
  type ProductSummary,
} from '../features/products/api'
import { messages } from '../locales'

vi.mock('../features/products/api')

// SCR-SEL-003 and SCR-SEL-004 edit mode (FEAT-013 T12). Each test names the acceptance criterion it shows.

const category = { id: 1795, name: { vi: 'Điện thoại Smartphone', en: 'Smartphones' } }
const vnd = (amount: number) => ({ amount, currency: 'VND' as const })

const summary = (patch: Partial<ProductSummary> = {}): ProductSummary => ({
  version: 3,
  productId: 'p1',
  title: 'Áo thun cotton cổ tròn',
  category,
  status: 'active',
  priceRange: { min: vnd(150000), max: vnd(220000) },
  availableStock: 15,
  variantCount: 2,
  updatedAt: '2026-11-30T10:00:00Z',
  ...patch,
})

const listed = (items: ProductSummary[], page = 1, total = items.length) => ({ ok: true as const, data: { items, page: { page, pageSize: 20, total } } })

const attributes: CategoryDetail['attributes'] = [
  { id: 1005, name: { vi: 'Chất liệu', en: 'Material' }, required: false, kind: 'text', selection: null, maxValues: null, allowsCustomValue: false, values: [] },
]

const stored = (patch: Partial<ProductDetail> = {}): ProductDetail => ({
  productId: 'p1',
  categoryId: 1795,
  category: { ...category, path: [] } as ProductDetail['category'],
  title: 'Áo thun cotton cổ tròn',
  description: 'Vải cotton 100%, thấm hút tốt, đủ size.',
  attributes: [{ attributeId: 1005, valueIds: [], texts: ['Cotton'] }],
  options: [{ name: 'Màu', values: ['Đỏ', 'Xanh'] }],
  variants: [
    { variantId: '11111111-1111-1111-1111-111111111111', optionValues: ['Đỏ'], price: vnd(150000), stock: { onHand: 10, reserved: 4, available: 6 } },
    { variantId: '22222222-2222-2222-2222-222222222222', optionValues: ['Xanh'], price: vnd(220000), stock: { onHand: 5, reserved: 0, available: 5 } },
  ],
  status: 'active',
  version: 3,
  createdAt: '2026-11-01T10:00:00Z',
  updatedAt: '2026-11-30T10:00:00Z',
  ...patch,
})

let mounted: VueWrapper | undefined

async function open(url: string, language: 'vi' | 'en' = 'en') {
  localStorage.setItem('hs-locale', language)
  const session: ProductsSession = {
    refresh: vi.fn<() => Promise<void>>().mockResolvedValue(undefined),
    markSignedOut: vi.fn<() => void>(),
    notify: vi.fn<ProductsSession['notify']>(),
  }
  const page = { template: '<p/>' }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', component: page },
      { path: '/products', name: 'product-list', component: ProductListPage },
      { path: '/products/new', component: page },
      { path: '/products/:productId', component: ProductEditorPage },
      { path: '/settings/pickup-payout', component: page },
    ],
  })
  await router.push(url)
  const Shell = defineComponent({ render: () => h('div', [h(RouterView), h(ModalHost)]) })
  const wrapper = mount(Shell, {
    attachTo: document.body,
    global: { plugins: [router, createHiveI18n(messages)], provide: { [productsSessionKey as symbol]: session } },
  })
  mounted = wrapper
  await flushPromises()
  return { wrapper, router, session }
}

const spaces = (text: string) => text.replace(/\s/g, ' ')
const value = (input: { element: Element }) => (input.element as HTMLInputElement).value

async function act(wrapper: VueWrapper, selector: string, event = 'click') {
  await wrapper.get(selector).trigger(event)
  await flushPromises()
}

async function pickFromMenu(wrapper: VueWrapper, item: string, row = 0) {
  const line = wrapper.findAll('[data-testid=table-row]')[row]!
  await line.get('[aria-haspopup=menu]').trigger('click')
  await flushPromises()
  await line.findAll('[role=menuitem]').find((m) => m.text() === item)!.trigger('click')
  await flushPromises()
}

beforeEach(() => {
  vi.mocked(loadProducts).mockReset().mockResolvedValue(listed([summary()]))
  vi.mocked(loadProduct).mockReset().mockResolvedValue({ ok: true, data: stored() })
  vi.mocked(loadCategory)
    .mockReset()
    .mockResolvedValue({ ok: true, data: { ...category, isLeaf: true, path: [], attributes } })
  vi.mocked(saveProduct).mockReset()
  vi.mocked(saveStock).mockReset()
  vi.mocked(saveStatus).mockReset()
})
afterEach(() => {
  mounted?.unmount()
  mounted = undefined
  document.body.innerHTML = ''
})

describe('ProductListPage (SCR-SEL-003)', () => {
  it('AC-013-1.2: a row shows title, category in the UI language, status, stock and variant count', async () => {
    for (const [language, categoryName, status] of [
      ['vi', 'Điện thoại Smartphone', 'Đang bán'],
      ['en', 'Smartphones', 'Active'],
    ] as const) {
      const { wrapper } = await open('/products', language)
      const row = wrapper.get('[data-testid=table-row]')

      expect(row.text()).toContain('Áo thun cotton cổ tròn')
      expect(row.get('[data-testid=row-category]').text()).toBe(categoryName)
      expect(row.get('[data-testid=row-status]').text()).toBe(status)
      expect(row.get('[data-testid=row-stock]').text()).toBe('15')
      expect(row.get('[data-testid=row-variants]').text()).toBe('2')
      expect(row.get('a').attributes('href')).toBe('/products/p1')
      wrapper.unmount()
      mounted = undefined
    }
  })

  it('AC-013-1.2: stock that could not be asked shows a dash and one notice', async () => {
    vi.mocked(loadProducts).mockResolvedValue(listed([summary({ availableStock: null })]))
    const { wrapper } = await open('/products')

    expect(wrapper.get('[data-testid=table-row] [data-testid=row-stock]').text()).toBe('—unknown')
    expect(wrapper.get('[data-testid=stock-unknown-notice]').text()).toContain('Stock numbers are unavailable right now.')
  })

  it('AC-013-1.3: the price shows as a range in the locale format, or once when both ends are equal', async () => {
    for (const [language, range] of [
      ['vi', '150.000 ₫ – 220.000 ₫'],
      ['en', '₫150,000 – ₫220,000'],
    ] as const) {
      const { wrapper } = await open('/products', language)
      expect(spaces(wrapper.get('[data-testid=table-row] [data-testid=row-price]').text())).toBe(range)
      wrapper.unmount()
      mounted = undefined
    }

    vi.mocked(loadProducts).mockResolvedValue(listed([summary({ priceRange: { min: vnd(150000), max: vnd(150000) } })]))
    const { wrapper } = await open('/products')
    expect(wrapper.get('[data-testid=table-row] [data-testid=row-price]').text()).toBe('₫150,000')
  })

  it('AC-013-1.7: a seller with no products sees the empty state with Create product', async () => {
    vi.mocked(loadProducts).mockResolvedValue(listed([]))
    const { wrapper, router } = await open('/products')

    expect(wrapper.get('[data-testid=no-products]').text()).toContain('No products yet')
    expect(wrapper.find('[role=tablist]').exists()).toBe(false)
    await act(wrapper, '[data-testid=empty-create]')
    expect(router.currentRoute.value.path).toBe('/products/new')
  })

  it('AC-013-1.8: nothing matching says so, and Clear resets the search and the filter', async () => {
    vi.mocked(loadProducts).mockResolvedValue(listed([]))
    const { wrapper, router } = await open('/products?q=quần&status=inactive')

    expect(wrapper.get('[data-testid=filtered-empty]').text()).toContain('Nothing matches "quần" in Inactive.')
    expect(loadProducts).toHaveBeenLastCalledWith({ page: 1, status: 'inactive', q: 'quần' })

    vi.mocked(loadProducts).mockResolvedValue(listed([summary()]))
    await act(wrapper, '[data-testid=clear-filters]')

    expect(router.currentRoute.value.query).toEqual({})
    expect(loadProducts).toHaveBeenLastCalledWith({ page: 1, status: 'all' })
    expect(value(wrapper.get('[data-testid=search]'))).toBe('')
  })

  it('AC-013-1.9: 45 products make 3 pages, and the pager moves between them', async () => {
    vi.mocked(loadProducts).mockImplementation(async (query) => listed([summary()], query?.page ?? 1, 45))
    const { wrapper, router } = await open('/products')
    const pager = () => wrapper.get('nav[aria-label=Pages]')

    expect(pager().findAll('button').map((b) => b.text()).filter(Boolean)).toEqual(['1', '2', '3'])
    await pager().findAll('button').find((b) => b.text() === '3')!.trigger('click')
    await flushPromises()

    expect(router.currentRoute.value.query).toEqual({ page: '3' })
    expect(loadProducts).toHaveBeenLastCalledWith({ page: 3, status: 'all' })
    expect(pager().get('[aria-current=page]').text()).toBe('3')
    await act(wrapper, '[aria-label="Previous page"]')
    expect(router.currentRoute.value.query).toEqual({ page: '2' })
  })

  it('a tab and the search start again from page 1; a refused query falls back to the default view', async () => {
    const { wrapper, router } = await open('/products?page=2')
    await wrapper.findAll('[role=tab]').find((tab) => tab.text() === 'Out of stock')!.trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ status: 'out_of_stock' })

    await wrapper.get('[data-testid=search]').setValue('  áo thun ')
    await act(wrapper, 'form[role=search]', 'submit')
    expect(router.currentRoute.value.query).toEqual({ status: 'out_of_stock', q: 'áo thun' })

    await router.push('/products?status=sold')
    await flushPromises()
    expect(router.currentRoute.value.fullPath).toBe('/products')
  })

  it('shows loading, then the error with a retry; the out-of-stock filter has its own message', async () => {
    let answer!: (value: Awaited<ReturnType<typeof loadProducts>>) => void
    vi.mocked(loadProducts).mockReturnValueOnce(new Promise((resolve) => (answer = resolve)))
    const { wrapper } = await open('/products?status=out_of_stock')
    expect(wrapper.find('[data-testid=list-loading]').exists()).toBe(true)

    answer({ ok: false, failure: { status: 503, code: 'common.dependency_unavailable', details: [] } })
    await flushPromises()
    expect(wrapper.get('[data-testid=list-error]').text()).toContain("Stock can't be checked right now")

    await act(wrapper, '[data-testid=list-retry]')
    expect(wrapper.find('[data-testid=table-row]').exists()).toBe(true)
  })

  it('AC-013-3.5: quick stock sends only the changed rows and shows a refusal under its variant', async () => {
    const { wrapper, session } = await open('/products')
    await act(wrapper, '[data-testid=table-row] [data-testid=row-set-stock]')

    const inputs = () => wrapper.findAll('[data-testid=stock-input]')
    const rows = () => wrapper.findAll('[data-testid=stock-row]')
    expect(inputs().map(value)).toEqual(['10', '5'])
    expect(rows()[0]!.get('[data-testid=stock-reserved]').text()).toContain('4')
    expect(wrapper.get('[data-testid=stock-save]').attributes('disabled')).toBeDefined()

    await inputs()[0]!.setValue('3')
    expect(rows()[0]!.get('[data-testid=stock-available]').text()).toContain('0')
    vi.mocked(saveStock).mockResolvedValueOnce({
      ok: false,
      failure: {
        status: 409,
        code: 'catalog.stock_reserved',
        details: [{ field: 'variants[0].onHand', code: 'catalog.stock_below_reserved', message: '4 units are reserved; stock cannot be set below that.' }],
      },
    })
    await act(wrapper, '[data-testid=stock-save]')

    expect(saveStock).toHaveBeenLastCalledWith('p1', [{ variantId: '11111111-1111-1111-1111-111111111111', onHand: 3 }])
    expect(rows()[0]!.text()).toContain('4 units are reserved')
    expect(rows()[1]!.text()).not.toContain('4 units are reserved')

    await inputs()[0]!.setValue('40')
    vi.mocked(saveStock).mockResolvedValueOnce({ ok: true, data: { variants: [] } })
    await act(wrapper, '[data-testid=stock-save]')

    expect(wrapper.find('[data-testid=quick-stock]').exists()).toBe(false)
    expect(session.notify).toHaveBeenCalledWith({ variant: 'success', title: 'Stock saved' })
    expect(loadProducts).toHaveBeenCalledTimes(2)
  })

  it('AC-015-4.1: an active row opens its product page on the storefront in a new tab, between Edit and Deactivate', async () => {
    const openTab = vi.fn<(url: string, target: string, features: string) => void>()
    vi.stubGlobal('open', openTab)
    const { wrapper } = await open('/products')

    await wrapper.get('[data-testid=table-row] [aria-haspopup=menu]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=table-row]').findAll('[role=menuitem]').map((m) => m.text())).toEqual(['Edit', 'View on storefront', 'Deactivate'])
    await wrapper.get('[data-testid=table-row] [aria-haspopup=menu]').trigger('click')

    await pickFromMenu(wrapper, 'View on storefront')
    expect(openTab).toHaveBeenCalledWith('http://localhost:5080/products/p1', '_blank', 'noopener')
    vi.unstubAllGlobals()
  })

  it('AC-015-4.2: an inactive row has no storefront link', async () => {
    vi.mocked(loadProducts).mockResolvedValue(listed([summary({ status: 'inactive' })]))
    const { wrapper } = await open('/products')

    await wrapper.get('[data-testid=table-row] [aria-haspopup=menu]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=table-row]').findAll('[role=menuitem]').map((m) => m.text())).toEqual(['Edit', 'Reactivate'])
  })

  it('AC-013-4.1 and 4.6: Deactivate asks first; cancel sends nothing; confirm saves and refetches', async () => {
    vi.mocked(saveStatus).mockResolvedValue({ ok: true, data: { productId: 'p1', status: 'inactive', version: 4, updatedAt: '2026-11-30T11:00:00Z' } })
    const { wrapper, session } = await open('/products')

    await pickFromMenu(wrapper, 'Deactivate')
    expect(wrapper.get('dialog').text()).toContain('Deactivate "Áo thun cotton cổ tròn"?')
    await act(wrapper, '[data-testid=confirm-cancel]')
    expect(saveStatus).not.toHaveBeenCalled()

    await pickFromMenu(wrapper, 'Deactivate')
    await act(wrapper, '[data-testid=confirm-ok]')
    expect(saveStatus).toHaveBeenCalledWith('p1', 'inactive')
    expect(session.notify).toHaveBeenCalledWith({ variant: 'success', title: 'Product deactivated' })
    expect(loadProducts).toHaveBeenCalledTimes(2)
  })

  it('AC-013-4.5 and 4.6: Reactivate does not ask; a refusal names the missing part and links to the settings', async () => {
    vi.mocked(loadProducts).mockResolvedValue(listed([summary({ status: 'inactive' })]))
    vi.mocked(saveStatus).mockResolvedValue({
      ok: false,
      failure: { status: 409, code: 'catalog.shop_not_ready', details: [{ field: 'shop.payout', code: 'catalog.shop_payout_missing' }] },
    })
    const { wrapper } = await open('/products')

    await pickFromMenu(wrapper, 'Reactivate')

    expect(wrapper.find('dialog').exists()).toBe(false)
    expect(saveStatus).toHaveBeenCalledWith('p1', 'active')
    const notice = wrapper.get('[data-testid=list-not-ready]')
    expect(notice.text()).toContain('Missing: Payout details')
    expect(notice.get('[data-testid=not-ready-link]').attributes('href')).toBe('/settings/pickup-payout')
    expect(wrapper.get('[data-testid=table-row] [data-testid=row-status]').text()).toBe('Inactive')
  })
})

describe('ProductEditorPage, edit mode (SCR-SEL-004)', () => {
  const inputs = (wrapper: VueWrapper, suffix: string) => wrapper.findAll(`[data-testid=variant-row] input[aria-label$=" ${suffix}"]`)

  it('AC-013-2.1: the form opens filled with the stored product and is not dirty', async () => {
    const { wrapper, router } = await open('/products/p1')

    expect(loadProduct).toHaveBeenCalledWith('p1')
    expect(wrapper.get('h1').text()).toBe('Edit product')
    expect(wrapper.get('[data-testid=product-status]').text()).toBe('Active')
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Smartphones')
    expect(value(wrapper.get('[data-testid=title]'))).toBe('Áo thun cotton cổ tròn')
    expect(value(wrapper.get('[data-testid=description]'))).toBe('Vải cotton 100%, thấm hút tốt, đủ size.')
    expect(value(wrapper.get('[data-testid=attribute-1005]'))).toBe('Cotton')
    expect(value(wrapper.get('[data-testid=option-0-name]'))).toBe('Màu')
    expect(value(wrapper.get('[data-testid=option-0-value-1]'))).toBe('Xanh')
    expect(inputs(wrapper, 'price').map(value)).toEqual(['150,000', '220,000'])
    expect(inputs(wrapper, 'on hand').map(value)).toEqual(['10', '5'])
    expect(wrapper.get('[data-testid=footer-note]').text()).toBe('Changes go live as soon as you save.')

    await router.push('/products')
    await flushPromises()
    expect(wrapper.find('dialog').exists()).toBe(false)
    expect(router.currentRoute.value.path).toBe('/products')
  })

  it('AC-013-3.2: each variant shows on hand, reserved and an available number that follows the input', async () => {
    const { wrapper } = await open('/products/p1')
    const row = () => wrapper.findAll('[data-testid=variant-row]')[0]!

    expect(row().get('[data-testid=reserved]').text()).toBe('4')
    expect(row().get('[data-testid=available]').text()).toBe('6')
    await inputs(wrapper, 'on hand')[0]!.setValue('40')
    expect(row().get('[data-testid=available]').text()).toBe('36')
    expect(row().find('[data-testid=stock-changed]').exists()).toBe(true)
  })

  it('AC-013-3.2: stock that cannot be loaded shows as a dash, and the other fields can still be saved', async () => {
    const unknown = stored({ variants: stored().variants.map((v) => ({ ...v, stock: null })) })
    vi.mocked(loadProduct).mockResolvedValue({ ok: true, data: unknown })
    vi.mocked(saveProduct).mockResolvedValue({ ok: true, data: { ...unknown, version: 4 } })
    const { wrapper } = await open('/products/p1')

    expect(wrapper.get('[data-testid=stock-unavailable]').text()).toContain("Stock can't be loaded right now.")
    expect(wrapper.findAll('[data-testid=variant-row]')[0]!.get('[data-testid=reserved]').text()).toBe('—')
    expect(inputs(wrapper, 'on hand')[0]!.attributes('disabled')).toBeDefined()

    await wrapper.get('[data-testid=title]').setValue('Áo thun cotton cổ tròn mới')
    await act(wrapper, 'form', 'submit')
    const sent = vi.mocked(saveProduct).mock.calls[0]![1]
    expect(sent.variants.every((v) => !('stock' in v))).toBe(true)
  })

  it('saves once with the version and a key, stays on the page, and the next save uses a new key', async () => {
    const { wrapper, router, session } = await open('/products/p1')
    vi.mocked(saveProduct).mockResolvedValue({ ok: true, data: stored({ title: 'Áo thun cotton cổ tròn mới', version: 4 }) })
    await wrapper.get('[data-testid=title]').setValue('Áo thun cotton cổ tròn mới')
    await act(wrapper, 'form', 'submit')

    const [productId, sent, key] = vi.mocked(saveProduct).mock.calls[0]!
    expect(productId).toBe('p1')
    expect(sent.version).toBe(3)
    expect(sent.attributes).toEqual([{ attributeId: 1005, valueIds: [], texts: ['Cotton'] }])
    expect(session.notify).toHaveBeenCalledWith({ variant: 'success', title: 'Changes saved' })
    expect(router.currentRoute.value.path).toBe('/products/p1')

    await act(wrapper, 'form', 'submit')
    expect(vi.mocked(saveProduct).mock.calls[1]![1].version).toBe(4)
    expect(vi.mocked(saveProduct).mock.calls[1]![2]).not.toBe(key)
  })

  it('AC-013-2.7: adding an option warns before anything changes, then replaces every variant without ids', async () => {
    const { wrapper } = await open('/products/p1')

    await act(wrapper, '[data-testid=add-option]')
    expect(wrapper.get('dialog').text()).toContain('Adding an option replaces all 2 current variants.')
    await act(wrapper, '[data-testid=confirm-cancel]')
    expect(wrapper.findAll('[data-testid=option]')).toHaveLength(1)
    expect(wrapper.find('[data-testid=replacement-warning]').exists()).toBe(false)

    await act(wrapper, '[data-testid=add-option]')
    await act(wrapper, '[data-testid=confirm-ok]')
    await wrapper.get('[data-testid=option-1-name]').setValue('Size')
    await wrapper.get('[data-testid=option-1-value-0]').setValue('M')
    await flushPromises()

    expect(wrapper.get('[data-testid=replacement-warning]').text()).toContain('All 2 current variants will be replaced when you save.')
    expect(inputs(wrapper, 'price').map(value)).toEqual(['', ''])
    for (const input of inputs(wrapper, 'price')) await input.setValue('150000')
    for (const input of inputs(wrapper, 'on hand')) await input.setValue('2')
    vi.mocked(saveProduct).mockResolvedValue({ ok: true, data: stored({ version: 4 }) })
    await act(wrapper, 'form', 'submit')

    const sent = vi.mocked(saveProduct).mock.calls[0]![1]
    expect(sent.variants).toHaveLength(2)
    expect(sent.variants.every((v) => !('variantId' in v) && v.stock === 2)).toBe(true)
  })

  it('names the variants a save will remove, and shows a reservation that blocks it (AC-013-2.6)', async () => {
    const { wrapper } = await open('/products/p1')
    await wrapper.get('[data-testid=option-0-value-1]').setValue('')
    await flushPromises()
    expect(wrapper.get('[data-testid=removal-note]').text()).toBe('1 variant will be removed when you save: Xanh.')

    vi.mocked(saveProduct).mockResolvedValue({
      ok: false,
      failure: {
        status: 409,
        code: 'catalog.stock_reserved',
        details: [{ field: 'variants[22222222-2222-2222-2222-222222222222]', code: 'catalog.variant_has_reservations', message: '3 units are reserved.' }],
      },
    })
    await act(wrapper, 'form', 'submit')

    expect(wrapper.get('[data-testid=reserved-alert]').text()).toContain('Xanh: 3 units are reserved.')
  })

  it('AC-013-2.10: another category asks first; keep leaves the attributes, change clears them', async () => {
    const { wrapper } = await open('/products/p1')
    const { loadChildren } = await import('../features/products/api')
    vi.mocked(loadChildren).mockResolvedValue({ ok: true, data: [{ id: 8061, name: { vi: 'Phụ kiện', en: 'Phone accessories' }, isLeaf: true }] })
    vi.mocked(loadCategory).mockResolvedValue({
      ok: true,
      data: { id: 8061, name: { vi: 'Phụ kiện', en: 'Phone accessories' }, isLeaf: true, path: [], attributes },
    })
    const pickOther = async () => {
      await act(wrapper, '[data-testid=choose-category]')
      const columns = wrapper.findAll('[data-testid=picker-column]')
      await columns[columns.length - 1]!.findAll('button')[0]!.trigger('click')
      await flushPromises()
      await act(wrapper, '[data-testid=picker-use]')
    }

    await pickOther()
    expect(wrapper.get('dialog').text()).toContain('The attributes you filled for "Smartphones" will be cleared.')
    await act(wrapper, '[data-testid=confirm-cancel]')
    expect(value(wrapper.get('[data-testid=attribute-1005]'))).toBe('Cotton')
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Smartphones')

    await pickOther()
    await act(wrapper, '[data-testid=confirm-ok]')
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Phone accessories')
    expect(value(wrapper.get('[data-testid=attribute-1005]'))).toBe('')
  })

  it('AC-013-2.11: leaving with unsaved changes asks; leaving sends nothing', async () => {
    const add = vi.spyOn(globalThis, 'addEventListener')
    const { wrapper, router } = await open('/products/p1')
    await wrapper.get('[data-testid=title]').setValue('Áo thun cotton đang sửa')
    await flushPromises()
    expect(add).toHaveBeenCalledWith('beforeunload', expect.any(Function))

    void router.push('/products')
    await flushPromises()
    expect(wrapper.get('dialog').text()).toContain('Your changes will be lost. The product stays as it was.')
    await act(wrapper, '[data-testid=confirm-cancel]')
    expect(router.currentRoute.value.path).toBe('/products/p1')

    void router.push('/products')
    await flushPromises()
    await act(wrapper, '[data-testid=confirm-ok]')
    expect(router.currentRoute.value.path).toBe('/products')
    expect(saveProduct).not.toHaveBeenCalled()
  })

  it('AC-013-2.12: a product changed elsewhere says so, and Reload brings the latest version', async () => {
    vi.mocked(saveProduct).mockResolvedValueOnce({ ok: false, failure: { status: 409, code: 'catalog.product_changed', details: [] } })
    const { wrapper } = await open('/products/p1')
    await wrapper.get('[data-testid=title]').setValue('Áo thun cotton đang sửa')
    await act(wrapper, 'form', 'submit')

    const notice = wrapper.get('[data-testid=changed-elsewhere]')
    expect(notice.text()).toContain('This product was changed elsewhere')
    expect(notice.text()).toContain("Your changes weren't saved.")
    expect(value(wrapper.get('[data-testid=title]'))).toBe('Áo thun cotton đang sửa')

    vi.mocked(loadProduct).mockResolvedValue({ ok: true, data: stored({ title: 'Áo thun đã đổi ở nơi khác', version: 5 }) })
    await act(wrapper, '[data-testid=reload]')

    expect(value(wrapper.get('[data-testid=title]'))).toBe('Áo thun đã đổi ở nơi khác')
    expect(wrapper.find('[data-testid=changed-elsewhere]').exists()).toBe(false)
    vi.mocked(saveProduct).mockResolvedValueOnce({ ok: true, data: stored({ version: 6 }) })
    await act(wrapper, 'form', 'submit')
    const calls = vi.mocked(saveProduct).mock.calls
    expect(calls[1]![1].version).toBe(5)
    expect(calls[1]![2]).toBe(calls[0]![2])
  })

  it('AC-013-4.6: the editor deactivates after asking, keeps unsaved edits and saves on the new version', async () => {
    vi.mocked(saveStatus).mockResolvedValue({ ok: true, data: { productId: 'p1', status: 'inactive', version: 4, updatedAt: '2026-11-30T11:00:00Z' } })
    vi.mocked(saveProduct).mockResolvedValue({ ok: true, data: stored({ status: 'inactive', version: 5 }) })
    const { wrapper } = await open('/products/p1')
    await wrapper.get('[data-testid=title]').setValue('Áo thun cotton đang sửa')

    await act(wrapper, '[data-testid=status-action]')
    await act(wrapper, '[data-testid=confirm-ok]')

    expect(saveStatus).toHaveBeenCalledWith('p1', 'inactive')
    expect(wrapper.get('[data-testid=product-status]').text()).toBe('Inactive')
    expect(wrapper.get('[data-testid=status-action]').text()).toBe('Reactivate')
    expect(wrapper.get('[data-testid=footer-note]').text()).toBe('This product is inactive. Saving keeps it inactive.')
    expect(value(wrapper.get('[data-testid=title]'))).toBe('Áo thun cotton đang sửa')
    await act(wrapper, 'form', 'submit')
    expect(vi.mocked(saveProduct).mock.calls[0]![1].version).toBe(4)
  })

  it("a product that is gone or another shop's shows not found", async () => {
    vi.mocked(loadProduct).mockResolvedValue({ ok: false, failure: { status: 404, code: 'common.not_found', details: [] } })
    const { wrapper } = await open('/products/p9')

    expect(wrapper.get('[data-testid=product-not-found]').text()).toContain('Product not found')
    expect(wrapper.find('form').exists()).toBe(false)
  })
})
