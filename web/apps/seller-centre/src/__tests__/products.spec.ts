import { createHiveI18n } from '@hivespace/core'
import { ModalHost } from '@hivespace/ui'
import { flushPromises, mount } from '@vue/test-utils'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'

import { ProductEditorPage, productsSessionKey, type ProductsSession } from '../features/products'
import { loadCategory, loadChildren, loadShopSetup, publishProduct, type CategoryDetail } from '../features/products/api'
import { checkForm, codePoints, rebuildGrid, toRequest, type ProductForm } from '../features/products/model'
import { messages } from '../locales'

vi.mock('../features/products/api')

// SCR-SEL-004 create mode (FEAT-012 T12). Each test names the acceptance criterion it shows.

const roots = [
  { id: 1789, name: { vi: 'Điện Thoại - Máy Tính Bảng', en: 'Phones & Tablets' }, isLeaf: false },
  { id: 8322, name: { vi: 'Nhà Cửa', en: 'Home & Living' }, isLeaf: false },
]
const phones = [
  { id: 1795, name: { vi: 'Điện thoại Smartphone', en: 'Smartphones' }, isLeaf: true },
  { id: 8061, name: { vi: 'Phụ kiện', en: 'Phone accessories' }, isLeaf: false },
]
const detail = (id = 1795, name = phones[0]!.name): CategoryDetail => ({
  id,
  name,
  isLeaf: true,
  path: [{ id: 1789, name: roots[0]!.name }],
  attributes: [
    { id: 1001, name: { vi: 'Thương hiệu', en: 'Brand' }, required: true, kind: 'list', selection: 'single', maxValues: 1, allowsCustomValue: false, values: [{ id: 5002, name: { vi: 'Samsung', en: 'Samsung' } }] },
    { id: 1003, name: { vi: 'Màu sắc', en: 'Color' }, required: false, kind: 'list', selection: 'multiple', maxValues: 3, allowsCustomValue: true, values: [{ id: 5201, name: { vi: 'Đen', en: 'Black' } }] },
    { id: 1005, name: { vi: 'Chất liệu', en: 'Material' }, required: false, kind: 'text', selection: null, maxValues: null, allowsCustomValue: false, values: [] },
  ],
})

async function mountEditor(language: 'vi' | 'en' = 'en') {
  localStorage.setItem('hs-locale', language)
  const session: ProductsSession = { refresh: vi.fn<() => Promise<void>>().mockResolvedValue(undefined), markSignedOut: vi.fn<() => void>(), notify: vi.fn<ProductsSession['notify']>() }
  const router = createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', component: { template: '<p data-testid="dashboard">dashboard</p>' } },
      { path: '/products', component: { template: '<p/>' } },
      { path: '/products/new', component: ProductEditorPage },
      { path: '/settings/pickup-payout', component: { template: '<p/>' } },
    ],
  })
  await router.push('/products/new')
  const Shell = defineComponent({ render: () => h('div', [h(RouterView), h(ModalHost)]) })
  const wrapper = mount(Shell, { attachTo: document.body, global: { plugins: [router, createHiveI18n(messages)], provide: { [productsSessionKey as symbol]: session } } })
  await flushPromises()
  return { wrapper, router, session }
}

async function pickSmartphones(wrapper: Awaited<ReturnType<typeof mountEditor>>['wrapper']) {
  await wrapper.get('[data-testid=choose-category]').trigger('click')
  await flushPromises()
  await wrapper.findAll('[data-testid=picker-column] button')[0]!.trigger('click')
  await flushPromises()
  await wrapper.findAll('[data-testid=picker-column]')[1]!.findAll('button')[0]!.trigger('click')
  await flushPromises()
  await wrapper.get('[data-testid=picker-use]').trigger('click')
  await flushPromises()
}

async function fillValid(wrapper: Awaited<ReturnType<typeof mountEditor>>['wrapper']) {
  await pickSmartphones(wrapper)
  await wrapper.get('[data-testid=title]').setValue('Điện thoại Samsung Galaxy A55')
  await wrapper.get('[data-testid=description]').setValue('Màn hình 6,6 inch, pin 5000 mAh, bảo hành 12 tháng.')
  const brand = wrapper.get('[data-testid=attribute-1001] input')
  await brand.trigger('focus')
  await wrapper.get('[data-testid=attribute-1001] [role=option]').trigger('mousedown')
  await wrapper.get('[data-testid=single-price]').setValue('150000')
  await wrapper.get('[data-testid=single-stock]').setValue('25')
}

async function addOption(wrapper: Awaited<ReturnType<typeof mountEditor>>['wrapper'], index: number, name: string, values: string[]) {
  await wrapper.get('[data-testid=add-option]').trigger('click')
  await wrapper.get(`[data-testid=option-${index}-name]`).setValue(name)
  for (const [j, value] of values.entries()) await wrapper.get(`[data-testid=option-${index}-value-${j}]`).setValue(value)
  await flushPromises()
}

describe('ProductEditorPage (SCR-SEL-004)', () => {
  beforeEach(() => {
    vi.mocked(loadShopSetup).mockReset().mockResolvedValue({ ok: true, data: { pickupAddress: true, payout: true } })
    vi.mocked(loadChildren).mockReset().mockImplementation(async (parentId?: number) => ({ ok: true, data: parentId === 1789 ? phones : parentId === undefined ? roots : [] }))
    vi.mocked(loadCategory).mockReset().mockResolvedValue({ ok: true, data: detail() })
    vi.mocked(publishProduct).mockReset()
  })

  it('AC-012-1.3: the picker lists names in the UI language and allows only a leaf', async () => {
    const { wrapper } = await mountEditor('vi')
    await wrapper.get('[data-testid=choose-category]').trigger('click')
    await flushPromises()

    expect(wrapper.findAll('[data-testid=picker-column] button').map((b) => b.text())).toEqual(['Điện Thoại - Máy Tính Bảng', 'Nhà Cửa'])
    await wrapper.findAll('[data-testid=picker-column] button')[0]!.trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=picker-use]').attributes('disabled')).toBeDefined()

    await wrapper.findAll('[data-testid=picker-column]')[1]!.findAll('button')[1]!.trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=picker-use]').attributes('disabled')).toBeDefined()

    await wrapper.findAll('[data-testid=picker-column]')[1]!.findAll('button')[0]!.trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=picker-use]').attributes('disabled')).toBeUndefined()
    await wrapper.get('[data-testid=picker-use]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Điện thoại Smartphone')
  })

  it('AC-012-1.3: attribute names show in the UI language', async () => {
    const vi_ = await mountEditor('vi')
    await pickSmartphones(vi_.wrapper)
    expect(vi_.wrapper.get('[data-testid=attribute-1001]').text()).toContain('Thương hiệu')
    expect(vi_.wrapper.get('[data-testid=attribute-1001]').text()).not.toContain('Brand')
    vi_.wrapper.unmount()

    const en = await mountEditor('en')
    await pickSmartphones(en.wrapper)
    expect(en.wrapper.get('[data-testid=attribute-1001]').text()).toContain('Brand')
    expect(en.wrapper.get('[data-testid=attribute-1001]').text()).not.toContain('Thương hiệu')
  })

  it('AC-012-1.4: attribute fields render by kind and selection', async () => {
    const { wrapper } = await mountEditor()
    await pickSmartphones(wrapper)

    expect(wrapper.get('[data-testid=attribute-1001]').attributes('data-kind')).toBe('list-single')
    expect(wrapper.get('[data-testid=attribute-1001] input').attributes('role')).toBe('combobox')
    expect(wrapper.get('[data-testid=attribute-1003]').attributes('data-kind')).toBe('list-multiple')
    expect(wrapper.get('[data-testid=attribute-1003]').text()).toContain('Choose up to 3. 0 of 3 chosen.')
    expect(wrapper.get('[data-testid=attribute-1003]').text()).toContain('Pick from the list or type your own.')
    expect(wrapper.get('[data-testid=attribute-1005]').element.tagName).toBe('INPUT')
    expect(wrapper.get('[data-testid=attribute-1005]').attributes('role')).toBeUndefined()
    expect(wrapper.get('[data-testid=attributes-card]').text()).toContain('Up to 100 characters.')
  })

  it('AC-012-1.2 and 1.17: publishes the body as typed and shows the confirmation with its actions', async () => {
    vi.mocked(publishProduct).mockResolvedValue({ ok: true, data: { productId: 'p1', title: 'Điện thoại <b>Samsung</b>', status: 'active', variantCount: 1, totalStock: 25 } })
    const { wrapper } = await mountEditor()
    await fillValid(wrapper)
    await wrapper.get('[data-testid=description]').setValue('Đoạn một.\n\nĐoạn hai <b>giảm giá</b> rất tốt.')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    const [body, key] = vi.mocked(publishProduct).mock.calls[0]!
    expect(body).toEqual({
      categoryId: 1795,
      title: 'Điện thoại Samsung Galaxy A55',
      description: 'Đoạn một.\n\nĐoạn hai <b>giảm giá</b> rất tốt.',
      attributes: [{ attributeId: 1001, valueIds: [5002], texts: [] }],
      options: [],
      variants: [{ optionValues: [], price: { amount: 150000, currency: 'VND' }, stock: 25 }],
    })
    expect(key).toMatch(/^[0-9a-f-]{36}$/)
    // Shown as text, never as markup.
    expect(wrapper.get('[data-testid=published-title]').text()).toBe('Điện thoại <b>Samsung</b>')
    expect(wrapper.get('[data-testid=published-title]').find('b').exists()).toBe(false)
    expect(wrapper.get('[data-testid=published-summary]').text()).toBe('1 variant · 25 in stock')
    expect(wrapper.get('[data-testid=back-dashboard]').text()).toBe('Back to dashboard')

    await wrapper.get('[data-testid=create-another]').trigger('click')
    await flushPromises()
    expect((wrapper.get('[data-testid=title]').element as HTMLInputElement).value).toBe('')
    await fillValid(wrapper)
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(vi.mocked(publishProduct).mock.calls[1]![1]).not.toBe(key)
  })

  it('AC-013-1.10: the confirmation offers View my products, which opens the list', async () => {
    vi.mocked(publishProduct).mockResolvedValue({ ok: true, data: { productId: 'p1', title: 't', status: 'active', variantCount: 1, totalStock: 1 } })
    const { wrapper, router } = await mountEditor()
    await fillValid(wrapper)
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[data-testid=view-products]').text()).toBe('View my products')
    await wrapper.get('[data-testid=view-products]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.path).toBe('/products')
  })

  it('reuses the Idempotency-Key on a retry after a network failure', async () => {
    vi.mocked(publishProduct).mockResolvedValueOnce({ ok: false, failure: { status: 0, code: 'network', details: [] } })
    vi.mocked(publishProduct).mockResolvedValueOnce({ ok: true, data: { productId: 'p1', title: 't', status: 'active', variantCount: 1, totalStock: 1 } })
    const { wrapper } = await mountEditor()
    await fillValid(wrapper)
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[data-testid=publish-failed]').exists()).toBe(true)

    await wrapper.get('form').trigger('submit')
    await flushPromises()
    const keys = vi.mocked(publishProduct).mock.calls.map((c) => c[1])
    expect(keys[0]).toBe(keys[1])
  })

  it('AC-012-2.2: two options give six rows, each with its own price and stock', async () => {
    const { wrapper } = await mountEditor()
    await addOption(wrapper, 0, 'Màu', ['Đỏ', 'Xanh'])
    await addOption(wrapper, 1, 'Size', ['M', 'L', 'XL'])

    const rows = wrapper.findAll('[data-testid=variant-row]')
    expect(rows).toHaveLength(6)
    expect(rows.map((r) => r.findAll('td').slice(0, 2).map((c) => c.text()).join('/'))).toEqual(['Đỏ/M', 'Đỏ/L', 'Đỏ/XL', 'Xanh/M', 'Xanh/L', 'Xanh/XL'])
    expect(wrapper.find('[aria-label="Xanh / XL price"]').exists()).toBe(true)
    expect(wrapper.find('[aria-label="Xanh / XL stock"]').exists()).toBe(true)
    expect(wrapper.get('[data-testid=variant-count]').text()).toBe('6 variants · up to 50')
  })

  it('AC-012-2.3: adding or removing a value rebuilds the full grid and keeps entered rows', async () => {
    const { wrapper } = await mountEditor()
    await addOption(wrapper, 0, 'Màu', ['Đỏ', 'Xanh'])
    await wrapper.get('[aria-label="Đỏ price"]').setValue('150000')
    await wrapper.get('[data-testid=option-0-value-2]').setValue('Vàng')
    await flushPromises()
    expect(wrapper.findAll('[data-testid=variant-row]')).toHaveLength(3)
    expect((wrapper.get('[aria-label="Đỏ price"]').element as HTMLInputElement).value).toBe('150,000')

    await wrapper.get('[data-testid=option-0-value-1]').setValue('')
    await flushPromises()
    expect(wrapper.findAll('[data-testid=variant-row]').map((r) => r.find('td').text())).toEqual(['Đỏ', 'Vàng'])
  })

  it('AC-012-2.4: the price shows in the locale format', async () => {
    for (const [language, shown, help] of [
      ['vi', '150.000', '1.000 ₫ – 100.000.000 ₫'],
      ['en', '150,000', '₫1,000 – ₫100,000,000'],
    ] as const) {
      const { wrapper } = await mountEditor(language)
      await wrapper.get('[data-testid=single-price]').setValue('150000')
      expect((wrapper.get('[data-testid=single-price]').element as HTMLInputElement).value).toBe(shown)
      expect(wrapper.text().replace(/\s/g, ' ')).toContain(help)
      wrapper.unmount()
    }
  })

  it('AC-012-3.7: Add option is disabled at two options', async () => {
    const { wrapper } = await mountEditor()
    await wrapper.get('[data-testid=add-option]').trigger('click')
    expect(wrapper.get('[data-testid=add-option]').attributes('disabled')).toBeUndefined()
    await wrapper.get('[data-testid=add-option]').trigger('click')

    expect(wrapper.findAll('[data-testid=option]')).toHaveLength(2)
    expect(wrapper.get('[data-testid=add-option]').attributes('disabled')).toBeDefined()
  })

  it('AC-012-4.4: a 409 shows the shop-not-ready panel naming the part, with a link to the settings', async () => {
    vi.mocked(publishProduct).mockResolvedValue({
      ok: false,
      failure: { status: 409, code: 'catalog.shop_not_ready', details: [{ field: 'shop.payout', code: 'catalog.shop_payout_missing' }] },
    })
    const { wrapper } = await mountEditor()
    await fillValid(wrapper)
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    const panel = wrapper.get('[data-testid=not-ready]')
    expect(panel.text()).toContain('Finish shop setup to publish products')
    expect(panel.text()).toContain('Missing: Payout details')
    expect(panel.get('[data-testid=not-ready-link]').attributes('href')).toBe('/settings/pickup-payout')
    expect(wrapper.get('[data-testid=publish]').attributes('disabled')).toBeUndefined()
  })

  it('U-20: a shop known to be incomplete on load shows the panel and disables Publish', async () => {
    vi.mocked(loadShopSetup).mockResolvedValue({ ok: true, data: { pickupAddress: false, payout: false } })
    const { wrapper } = await mountEditor()

    expect(wrapper.get('[data-testid=not-ready]').text()).toContain('Missing: Pickup address, Payout details')
    expect(wrapper.get('[data-testid=publish]').attributes('disabled')).toBeDefined()
  })

  it('maps server field errors to their inputs with the server message', async () => {
    vi.mocked(publishProduct).mockResolvedValue({
      ok: false,
      failure: { status: 400, code: 'common.validation_failed', details: [{ field: 'attributes[1001]', code: 'catalog.attribute_value_invalid', message: 'This value is not in the attribute\'s list.' }] },
    })
    const { wrapper } = await mountEditor()
    await fillValid(wrapper)
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[data-testid=attribute-1001]').text()).toContain("This value is not in the attribute's list.")
  })

  it('AC-012-1.18: leaving a dirty form asks first; Stay keeps the values, Leave goes', async () => {
    const add = vi.spyOn(globalThis, 'addEventListener')
    const { wrapper, router } = await mountEditor()
    await wrapper.get('[data-testid=title]').setValue('Một sản phẩm đang nhập')
    await flushPromises()
    expect(add).toHaveBeenCalledWith('beforeunload', expect.any(Function))

    void router.push('/')
    await flushPromises()
    expect(wrapper.get('dialog').text()).toContain('What you entered will be lost. Nothing has been saved.')
    await wrapper.get('[data-testid=confirm-cancel]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.path).toBe('/products/new')
    expect((wrapper.get('[data-testid=title]').element as HTMLInputElement).value).toBe('Một sản phẩm đang nhập')

    void router.push('/')
    await flushPromises()
    await wrapper.get('[data-testid=confirm-ok]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.path).toBe('/')
    expect(publishProduct).not.toHaveBeenCalled()
  })

  it('a clean form leaves without asking', async () => {
    const { wrapper, router } = await mountEditor()
    await router.push('/')
    await flushPromises()

    expect(wrapper.find('dialog').exists()).toBe(false)
    expect(router.currentRoute.value.path).toBe('/')
  })

  it('AC-012-1.19: changing category with attribute values asks; Keep keeps them, Change clears only the attributes', async () => {
    vi.mocked(loadCategory).mockImplementation(async (id: number) => ({ ok: true, data: detail(id, id === 8061 ? phones[1]!.name : phones[0]!.name) }))
    vi.mocked(loadChildren).mockImplementation(async (parentId?: number) => ({
      ok: true,
      data: parentId === 1789 ? [phones[0]!, { ...phones[1]!, isLeaf: true }] : parentId === undefined ? roots : [],
    }))
    const { wrapper } = await mountEditor()
    await fillValid(wrapper)

    const pickOther = async () => {
      await wrapper.get('[data-testid=choose-category]').trigger('click')
      await flushPromises()
      await wrapper.findAll('[data-testid=picker-column]')[1]!.findAll('button')[1]!.trigger('click')
      await flushPromises()
      await wrapper.get('[data-testid=picker-use]').trigger('click')
      await flushPromises()
    }

    await pickOther()
    expect(wrapper.get('dialog').text()).toContain('The attributes you filled for "Smartphones" will be cleared.')
    await wrapper.get('[data-testid=confirm-cancel]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Smartphones')
    expect((wrapper.get('[data-testid=attribute-1001] input').element as HTMLInputElement).value).toBe('Samsung')

    await pickOther()
    await wrapper.get('[data-testid=confirm-ok]').trigger('click')
    await flushPromises()
    expect(wrapper.get('[data-testid=category-path]').text()).toContain('Phone accessories')
    expect((wrapper.get('[data-testid=attribute-1001] input').element as HTMLInputElement).value).toBe('')
    expect((wrapper.get('[data-testid=title]').element as HTMLInputElement).value).toBe('Điện thoại Samsung Galaxy A55')
    expect((wrapper.get('[data-testid=single-price]').element as HTMLInputElement).value).toBe('150,000')
  })

  it('client checks report every problem at its field, with a summary from three', async () => {
    const { wrapper } = await mountEditor()
    await wrapper.get('[data-testid=title]').setValue('Short')
    await wrapper.get('form').trigger('submit')
    await flushPromises()

    expect(wrapper.text()).toContain('Choose a category.')
    expect(wrapper.text()).toContain('Enter at least 10 characters.')
    expect(wrapper.find('[data-testid=error-summary]').exists()).toBe(true)
    expect(publishProduct).not.toHaveBeenCalled()
  })
})

describe('product form model (technical-design §3.2 mirror)', () => {
  const form = (patch: Partial<ProductForm> = {}): ProductForm => ({
    categoryId: 1795,
    title: 'Điện thoại Samsung Galaxy A55',
    description: 'Màn hình 6,6 inch, pin 5000 mAh.',
    attributes: { 1001: { valueIds: [5002], texts: [] } },
    options: [],
    single: { price: 150000, stock: '25' },
    variants: [],
    ...patch,
  })

  it('counts code points after NFC like the server (D-6)', () => {
    expect(codePoints('Điện thoại'.normalize('NFD'))).toBe(10)
    expect(codePoints('😀')).toBe(1)
  })

  it('AC-012-2.3: rebuildGrid keeps rows by combination ignoring case and starts new rows empty', () => {
    const previous = [{ combination: ['Đỏ'], price: 1000, stock: '3' }]
    const grid = rebuildGrid([{ name: 'Màu', values: ['đỏ', 'Xanh', ''] }], previous)

    expect(grid).toEqual([
      { combination: ['đỏ'], price: 1000, stock: '3' },
      { combination: ['Xanh'], price: null, stock: '' },
    ])
  })

  it('AC-012-3.4: equal values ignoring case are a duplicate and count once in the grid', () => {
    const options = [{ name: 'Màu', values: ['Đỏ', 'đỏ', ''] }]
    expect(rebuildGrid(options, [])).toHaveLength(1)
    expect(checkForm(form({ options, variants: rebuildGrid(options, []) }), [])).toContainEqual({ field: 'options[0].values[1]', key: 'duplicateValue' })
  })

  it('AC-012-3.5: more than 50 combinations is a problem at variants', () => {
    const options = [
      { name: 'A', values: [...Array.from({ length: 8 }, (_, i) => `a${i}`), ''] },
      { name: 'B', values: [...Array.from({ length: 7 }, (_, i) => `b${i}`), ''] },
    ]
    expect(checkForm(form({ options }), [])).toContainEqual({ field: 'variants', key: 'tooManyVariants', args: { max: 50 } })
  })

  it('toRequest drops empty attributes and trailing value inputs and sends variants in grid order', () => {
    const options = [{ name: 'Màu', values: ['Đỏ', 'Xanh', ''] }]
    const request = toRequest(form({ options, variants: [{ combination: ['Đỏ'], price: 1000, stock: '1' }, { combination: ['Xanh'], price: 2000, stock: '0' }], attributes: { 1001: { valueIds: [5002], texts: [] }, 1003: { valueIds: [], texts: [] } } }), detail().attributes)

    expect(request.attributes).toEqual([{ attributeId: 1001, valueIds: [5002], texts: [] }])
    expect(request.options).toEqual([{ name: 'Màu', values: ['Đỏ', 'Xanh'] }])
    expect(request.variants).toEqual([
      { optionValues: ['Đỏ'], price: { amount: 1000, currency: 'VND' }, stock: 1 },
      { optionValues: ['Xanh'], price: { amount: 2000, currency: 'VND' }, stock: 0 },
    ])
  })

  it('checks prices, stock and the multi-value maximum', () => {
    const attributes = detail().attributes
    const problems = checkForm(form({ single: { price: 999, stock: '1.5' }, attributes: { 1001: { valueIds: [5002], texts: [] }, 1003: { valueIds: [5201], texts: ['a', 'b', 'c'] } } }), attributes)

    expect(problems).toContainEqual({ field: 'variants[0].price', key: 'priceRange', args: { min: 1000, max: 100_000_000 } })
    expect(problems).toContainEqual({ field: 'variants[0].stock', key: 'stockRange', args: { max: 999_999 } })
    expect(problems).toContainEqual({ field: 'attributes[1003]', key: 'tooManyValues', args: { max: 3 } })
  })
})
