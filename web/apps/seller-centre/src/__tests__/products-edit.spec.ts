import { describe, expect, it } from 'vitest'

import {
  afterSave,
  changeProblem,
  checkForm,
  fromProduct,
  matchSaved,
  rebase,
  rebuildEditGrid,
  removedVariants,
  startEdit,
  toUpdateRequest,
  type EditableProduct,
  type ProductForm,
  type Saved,
} from '../features/products/model'

// SCR-SEL-004 edit mode's model (FEAT-013 T11). Each test names the acceptance criterion it shows.

const red = { onHand: 10, reserved: 4, available: 6 }

const product = (stocked = true): EditableProduct => ({
  categoryId: 1795,
  title: 'Áo thun cotton cổ tròn',
  description: 'Vải cotton 100%, thấm hút tốt, đủ size.',
  attributes: [],
  options: [{ name: 'Màu', values: ['Đỏ', 'Xanh'] }],
  variants: [
    { variantId: 'id-do', optionValues: ['Đỏ'], price: { amount: 150000 }, stock: stocked ? red : null },
    { variantId: 'id-xanh', optionValues: ['Xanh'], price: { amount: 220000 }, stock: stocked ? { onHand: 5, reserved: 0, available: 5 } : null },
  ],
})

const withoutOptions = (): EditableProduct => ({
  ...product(),
  options: [],
  variants: [{ variantId: 'id-only', optionValues: [], price: { amount: 150000 }, stock: red }],
})

/** What the page does when the options change. */
const regrid = (form: ProductForm, saved: Saved) => {
  form.variants = rebuildEditGrid(form.options, form.variants, saved)
}
const body = (form: ProductForm, saved: Saved) => toUpdateRequest(form, [], saved, 3)
const keptIds = (form: ProductForm, saved: Saved) => body(form, saved).variants.map((v) => ('variantId' in v ? v.variantId : undefined))

describe('edit mode form', () => {
  it('opens a product as it is stored (AC-013-2.1)', () => {
    const { form, saved } = fromProduct(product())

    expect(form.options).toEqual([{ name: 'Màu', values: ['Đỏ', 'Xanh', ''], saved: 0 }])
    expect(form.variants.map((v) => [v.combination, v.price, v.stock])).toEqual([[['Đỏ'], 150000, '10'], [['Xanh'], 220000, '5']])
    expect(removedVariants(form, saved)).toEqual([])
  })

  it('adding the value "Vàng" keeps the ids of Đỏ and Xanh and adds one variant without an id (AC-013-2.4)', () => {
    const { form, saved } = fromProduct(product())
    form.options[0]!.values = ['Đỏ', 'Xanh', 'Vàng', '']
    regrid(form, saved)
    Object.assign(form.variants[2]!, { price: 180000, stock: '5' })

    const sent = body(form, saved)

    expect(sent.version).toBe(3)
    expect(sent.variants).toEqual([
      { variantId: 'id-do', optionValues: ['Đỏ'], price: { amount: 150000, currency: 'VND' } },
      { variantId: 'id-xanh', optionValues: ['Xanh'], price: { amount: 220000, currency: 'VND' } },
      { optionValues: ['Vàng'], price: { amount: 180000, currency: 'VND' }, stock: 5 },
    ])
  })

  it('removing a value names its variant as removed, and putting it back restores it', () => {
    const { form, saved } = fromProduct(product())
    form.options[0]!.values = ['Đỏ', '']
    regrid(form, saved)
    expect(removedVariants(form, saved).map((v) => v.variantId)).toEqual(['id-xanh'])

    form.options[0]!.values = ['Đỏ', 'Xanh', '']
    regrid(form, saved)

    expect(removedVariants(form, saved)).toEqual([])
    expect(form.variants[1]).toEqual({ combination: ['Xanh'], price: 220000, stock: '5' })
    expect(body(form, saved).variants[1]).not.toHaveProperty('stock')
  })

  it('a value spelled differently is another variant, as the server compares it (D-5)', () => {
    const { form, saved } = fromProduct(product())
    form.options[0]!.values = ['đỏ', 'Xanh', '']
    regrid(form, saved)

    expect(keptIds(form, saved)).toEqual([undefined, 'id-xanh'])
  })

  it('renaming an option keeps the ids (BR-013-3)', () => {
    const { form, saved } = fromProduct(product())
    form.options[0]!.name = 'Màu sắc'
    regrid(form, saved)

    expect(keptIds(form, saved)).toEqual(['id-do', 'id-xanh'])
  })

  it('adding an option drops every id and starts every row empty (AC-013-2.7)', () => {
    const { form, saved } = fromProduct(product())
    form.options.push({ name: 'Size', values: ['M', 'L', ''] })
    regrid(form, saved)

    expect(form.variants).toHaveLength(4)
    expect(form.variants.every((v) => v.price === null && v.stock === '')).toBe(true)
    expect(keptIds(form, saved)).toEqual([undefined, undefined, undefined, undefined])
    expect(body(form, saved).variants.every((v) => 'stock' in v)).toBe(true)
    expect(removedVariants(form, saved)).toHaveLength(2)
  })

  it('removing the option drops every id, and another option with the same values does not bring them back (AC-013-2.7)', () => {
    const { form, saved } = fromProduct(product())
    form.options = []
    regrid(form, saved)
    expect(matchSaved(form.options, saved, [])).toBeUndefined()

    form.options = [{ name: 'Size', values: ['Đỏ', 'Xanh', ''] }]
    regrid(form, saved)

    expect(keptIds(form, saved)).toEqual([undefined, undefined])
  })

  it('a product without options keeps its one variant', () => {
    const { form, saved } = fromProduct(withoutOptions())

    expect(form.single).toEqual({ price: 150000, stock: '10' })
    expect(body(form, saved).variants).toEqual([{ variantId: 'id-only', optionValues: [], price: { amount: 150000, currency: 'VND' } }])
  })
})

describe('stock sent by a save', () => {
  it('leaves out a stock input that did not change, and sends the changed one (D-4)', () => {
    const { form, saved } = fromProduct(product())
    form.variants[0]!.stock = ' 010 '
    form.variants[1]!.stock = '40'

    const [unchanged, changed] = body(form, saved).variants

    expect(unchanged).not.toHaveProperty('stock')
    expect(changed).toHaveProperty('stock', 40)
  })

  it('checks an emptied stock input instead of leaving it out', () => {
    const { form, saved } = fromProduct(product())
    form.variants[0]!.stock = ''

    expect(checkForm(form, [], saved).map((p) => p.field)).toContain('variants[0].stock')
    expect(body(form, saved).variants[0]).toHaveProperty('stock', -1)
  })

  it('never sends or checks a stock that could not be loaded', () => {
    const { form, saved } = fromProduct(product(false))

    expect(checkForm(form, [], saved)).toEqual([])
    expect(body(form, saved).variants.every((v) => !('stock' in v))).toBe(true)
  })
})

describe('editing session', () => {
  it('reuses its key until a save is applied, then takes a new one (TAC-013-1)', () => {
    const session = startEdit(3)
    // A failed save changes nothing, so the retry sends the same key; a reload or status change keeps it too.
    expect(rebase(session, 4)).toEqual({ version: 4, key: session.key })

    const next = afterSave(5)

    expect(next.version).toBe(5)
    expect(next.key).not.toBe(session.key)
  })
})

describe('refused and failed changes', () => {
  const id = '01930000-0000-7000-8000-000000000001'
  const detail = (field: string, code: string) => ({ field, code, message: code })

  it('splits reserved stock into cells and removed variants (AC-013-2.6, 3.3)', () => {
    const problem = changeProblem({
      status: 409,
      code: 'catalog.stock_reserved',
      details: [detail('variants[1].stock', 'catalog.stock_below_reserved'), detail(`variants[${id}]`, 'catalog.variant_has_reservations')],
    })

    expect(problem).toEqual({
      kind: 'reserved',
      cells: [detail('variants[1].stock', 'catalog.stock_below_reserved')],
      removed: [{ variantId: id, message: 'catalog.variant_has_reservations' }],
    })
  })

  it.each([
    { status: 409, code: 'catalog.product_changed', details: [], kind: 'changed' },
    { status: 400, code: 'common.validation_failed', details: [detail('variants[0].variantId', 'catalog.variant_not_found')], kind: 'changed' },
    { status: 400, code: 'common.validation_failed', details: [detail('title', 'catalog.title_too_short')], kind: 'invalid' },
    { status: 503, code: 'common.dependency_unavailable', details: [], kind: 'unavailable' },
    { status: 404, code: 'common.not_found', details: [], kind: 'notFound' },
    { status: 401, code: 'common.unauthenticated', details: [], kind: 'signedOut' },
    { status: 403, code: 'common.forbidden', details: [], kind: 'forbidden' },
    { status: 0, code: 'network', details: [], kind: 'failed' },
  ])('reads $status $code as $kind (AC-013-2.12)', ({ kind, ...failure }) => {
    expect(changeProblem(failure).kind).toBe(kind)
  })

  it('names what the shop still misses (AC-013-4.5)', () => {
    const problem = changeProblem({ status: 409, code: 'catalog.shop_not_ready', details: [detail('shop.payout', 'catalog.shop_payout_missing')] })

    expect(problem).toEqual({ kind: 'notReady', missing: ['payout'] })
  })
})
