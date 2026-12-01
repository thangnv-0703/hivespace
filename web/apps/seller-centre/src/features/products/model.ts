// SCR-SEL-004's form model, kept pure so the rules are unit-tested apart from the page (FEAT-012 §5.11, ui-design SCR-SEL-004).
// The client checks mirror technical-design §3.2; the server stays the authority and its messages win.

export const LIMITS = {
  titleMin: 10,
  titleMax: 120,
  descriptionMin: 20,
  descriptionMax: 5000,
  options: 2,
  optionName: 20,
  optionValues: 20,
  optionValue: 30,
  variants: 50,
  priceMin: 1000,
  priceMax: 100_000_000,
  stockMax: 999_999,
  attributeText: 100,
} as const

/** Lengths as the server counts them: code points after NFC (technical-design D-6). */
export const codePoints = (text: string) => [...text.normalize('NFC')].length

/** The server's line cleaning: NFC, control and format characters dropped, whitespace collapsed, trimmed. */
export const cleanLine = (text: string) =>
  text
    .normalize('NFC')
    .replace(/[\p{Cc}\p{Cf}]/gu, (c) => (/\s/.test(c) ? ' ' : ''))
    .replace(/\s+/g, ' ')
    .trim()

export interface OptionInput {
  name: string
  /** The value inputs; the last one is always the empty "Add a value" input (ui-design U-19). */
  values: string[]
  /** In edit mode, the position of the saved option this one was loaded from; an added option has none. */
  saved?: number
}

export interface VariantInput {
  combination: string[]
  price: number | null
  stock: string
}

/** The option's real values: cleaned, without the trailing empty inputs. */
export const valuesOf = (option: OptionInput) => option.values.map(cleanLine).filter((v) => v !== '')

/** The distinct values (ignoring case, first spelling kept) that make the grid; a duplicate is an error on its input instead. */
export function distinctValues(option: OptionInput): string[] {
  const seen = new Set<string>()
  return valuesOf(option).filter((v) => {
    const key = v.toLocaleLowerCase()
    if (seen.has(key)) return false
    seen.add(key)
    return true
  })
}

export function gridSize(options: OptionInput[]): number {
  return options.reduce((n, o) => n * distinctValues(o).length, 1)
}

/**
 * Every combination of the current values, first option outer (AC-012-2.2, 2.3). A combination that still exists keeps its
 * price and stock, matched ignoring case (ui-design U-19); a new one starts empty. Without options it is the single variant.
 */
export function rebuildGrid(options: OptionInput[], previous: VariantInput[]): VariantInput[] {
  const lists = options.map(distinctValues)
  if (lists.some((l) => l.length === 0)) return []
  let combinations: string[][] = [[]]
  for (const list of lists) combinations = combinations.flatMap((prefix) => list.map((v) => [...prefix, v]))
  const key = (c: string[]) => c.map((v) => v.toLocaleLowerCase()).join('\u001f')
  const old = new Map(previous.map((v) => [key(v.combination), v]))
  return combinations.map((combination) => {
    const kept = old.get(key(combination))
    return { combination, price: kept?.price ?? null, stock: kept?.stock ?? '' }
  })
}

export interface CategoryAttribute {
  id: number
  name: { vi: string; en: string }
  required: boolean
  kind: 'list' | 'text'
  selection: 'single' | 'multiple' | null
  maxValues: number | null
  allowsCustomValue: boolean
  values: { id: number; name: { vi: string; en: string } }[]
}

/** One attribute's entries: picked value ids and typed texts (a text attribute has one text). */
export interface AttributeAnswer {
  valueIds: number[]
  texts: string[]
}

export interface ProductForm {
  categoryId: number | null
  title: string
  description: string
  attributes: Record<number, AttributeAnswer>
  options: OptionInput[]
  /** With no options, the single variant's price and stock. */
  single: { price: number | null; stock: string }
  variants: VariantInput[]
}

/** The `createProduct` body (technical-design §3.1): empty attributes omitted, variants in grid order, price as Money. */
export function toRequest(form: ProductForm, attributes: CategoryAttribute[]) {
  const stock = (s: string) => (s.trim() === '' ? -1 : Number(s.trim()))
  return {
    categoryId: form.categoryId ?? 0,
    title: form.title,
    description: form.description,
    attributes: attributes
      .map((a) => ({ attributeId: a.id, valueIds: form.attributes[a.id]?.valueIds ?? [], texts: (form.attributes[a.id]?.texts ?? []).filter((t) => t.trim() !== '') }))
      .filter((a) => a.valueIds.length + a.texts.length > 0),
    options: form.options.map((o) => ({ name: o.name, values: valuesOf(o) })),
    variants:
      form.options.length === 0
        ? [{ optionValues: [], price: { amount: form.single.price ?? 0, currency: 'VND' as const }, stock: stock(form.single.stock) }]
        : form.variants.map((v) => ({ optionValues: v.combination, price: { amount: v.price ?? 0, currency: 'VND' as const }, stock: stock(v.stock) })),
  }
}

/** A client-side problem, keyed like the server's `details[].field`, with the message key and its arguments. */
export interface Problem {
  field: string
  key: string
  args?: Record<string, number>
}

/**
 * The client checks of ui-design SCR-SEL-004 *error*, in form order, mirroring technical-design §3.2. In edit mode `saved`
 * is given: a kept variant whose stock could not be loaded has no stock to check.
 */
export function checkForm(form: ProductForm, attributes: CategoryAttribute[], saved?: Saved): Problem[] {
  const problems: Problem[] = []
  const length = (field: string, text: string, min: number, max: number, name: string) => {
    const n = codePoints(text.trim())
    if (n === 0) problems.push({ field, key: `${name}Required` })
    else if (n < min) problems.push({ field, key: 'tooShort', args: { min } })
    else if (n > max) problems.push({ field, key: 'tooLong', args: { max } })
  }

  if (!form.categoryId) problems.push({ field: 'categoryId', key: 'categoryRequired' })
  length('title', cleanLine(form.title), LIMITS.titleMin, LIMITS.titleMax, 'title')
  length('description', form.description, LIMITS.descriptionMin, LIMITS.descriptionMax, 'description')

  for (const a of attributes) {
    const answer = form.attributes[a.id] ?? { valueIds: [], texts: [] }
    const texts = answer.texts.map(cleanLine).filter((t) => t !== '')
    const count = answer.valueIds.length + texts.length
    const field = `attributes[${a.id}]`
    if (texts.some((t) => codePoints(t) > LIMITS.attributeText)) problems.push({ field, key: 'tooLong', args: { max: LIMITS.attributeText } })
    else if (a.selection === 'multiple' && a.maxValues && count > a.maxValues) problems.push({ field, key: 'tooManyValues', args: { max: a.maxValues } })
    else if (a.required && count === 0) problems.push({ field, key: 'attributeRequired' })
  }

  form.options.forEach((o, i) => {
    const name = cleanLine(o.name)
    if (!name) problems.push({ field: `options[${i}].name`, key: 'optionNameRequired' })
    else if (codePoints(name) > LIMITS.optionName) problems.push({ field: `options[${i}].name`, key: 'tooLong', args: { max: LIMITS.optionName } })
    const values = valuesOf(o)
    if (values.length === 0) problems.push({ field: `options[${i}].values`, key: 'optionValuesRequired' })
    else if (values.length > LIMITS.optionValues) problems.push({ field: `options[${i}].values`, key: 'tooManyValues', args: { max: LIMITS.optionValues } })
    const seen = new Set<string>()
    o.values.forEach((raw, j) => {
      const value = cleanLine(raw)
      if (!value) return
      if (codePoints(value) > LIMITS.optionValue) problems.push({ field: `options[${i}].values[${j}]`, key: 'tooLong', args: { max: LIMITS.optionValue } })
      else if (seen.has(value.toLocaleLowerCase())) problems.push({ field: `options[${i}].values[${j}]`, key: 'duplicateValue' })
      seen.add(value.toLocaleLowerCase())
    })
  })
  if (form.options.length > 0 && gridSize(form.options) > LIMITS.variants) problems.push({ field: 'variants', key: 'tooManyVariants', args: { max: LIMITS.variants } })

  const price = (field: string, value: number | null) => {
    if (value === null || value < LIMITS.priceMin || value > LIMITS.priceMax) problems.push({ field, key: 'priceRange', args: { min: LIMITS.priceMin, max: LIMITS.priceMax } })
  }
  const stock = (field: string, value: string, combination: string[]) => {
    if (saved && matchSaved(form.options, saved, combination)?.stock === null) return
    const n = Number(value.trim())
    if (value.trim() === '' || !Number.isInteger(n) || n < 0 || n > LIMITS.stockMax) problems.push({ field, key: 'stockRange', args: { max: LIMITS.stockMax } })
  }
  if (form.options.length === 0) {
    price('variants[0].price', form.single.price)
    stock('variants[0].stock', form.single.stock, [])
  } else if (gridSize(form.options) <= LIMITS.variants) {
    form.variants.forEach((v, k) => {
      price(`variants[${k}].price`, v.price)
      stock(`variants[${k}].stock`, v.stock, v.combination)
    })
  }
  return problems
}

// ---- SCR-SEL-004 edit mode (FEAT-013 §5.8, ui-design SCR-SEL-004 edit mode) ----

export interface StockNumbers {
  onHand: number
  reserved: number
  available: number
}

/** A variant as the product was loaded. `stock` is null when Inventory could not be asked. */
export interface SavedVariant {
  variantId: string
  combination: string[]
  price: number
  stock: StockNumbers | null
}

/** What the editor opened: the base for deciding which rows are kept variants and which stock changed. */
export interface Saved {
  optionNames: string[]
  variants: SavedVariant[]
}

/** The fields of `ProductDetail` (technical-design §3.1) the editor reads. */
export interface EditableProduct {
  categoryId: number
  title: string
  description: string
  attributes: { attributeId: number; valueIds: number[]; texts: string[] }[]
  options: { name: string; values: string[] }[]
  variants: { variantId: string; optionValues: string[]; price: { amount: number }; stock: StockNumbers | null }[]
}

const onHandText = (stock: StockNumbers | null) => (stock ? String(stock.onHand) : '')

export function fromProduct(product: EditableProduct): { form: ProductForm; saved: Saved } {
  const variants = product.variants.map((v) => ({ variantId: v.variantId, combination: v.optionValues, price: v.price.amount, stock: v.stock }))
  const rows = variants.map((v) => ({ combination: [...v.combination], price: v.price, stock: onHandText(v.stock) }))
  const only = product.options.length === 0 ? rows[0] : undefined
  return {
    saved: { optionNames: product.options.map((o) => o.name), variants },
    form: {
      categoryId: product.categoryId,
      title: product.title,
      description: product.description,
      attributes: Object.fromEntries(product.attributes.map((a) => [a.attributeId, { valueIds: [...a.valueIds], texts: [...a.texts] }])),
      // Each option ends with the empty "Add a value" input (ui-design U-19).
      options: product.options.map((o, i) => ({ name: o.name, values: [...o.values, ''], saved: i })),
      single: only ? { price: only.price, stock: only.stock } : { price: null, stock: '' },
      variants: product.options.length === 0 ? [] : rows,
    },
  }
}

/** Whether the form still has the saved options: renaming one keeps it, adding or removing one does not (AC-013-2.7). */
export const sameOptions = (options: OptionInput[], saved: Saved) =>
  options.length === saved.optionNames.length &&
  options.every((o, i) => o.saved === i || cleanLine(o.name) === saved.optionNames[i])

/**
 * The saved variant a row still is: same options and the same combination, spelled the same (D-5). Such a row keeps its
 * `variantId`; any other row is a new variant (BR-013-3).
 */
export function matchSaved(options: OptionInput[], saved: Saved, combination: string[]): SavedVariant | undefined {
  if (!sameOptions(options, saved)) return undefined
  return saved.variants.find((v) => v.combination.length === combination.length && v.combination.every((value, i) => value === combination[i]))
}

/** `rebuildGrid` for edit mode: a saved combination that comes back gets its saved price and stock again. */
export function rebuildEditGrid(options: OptionInput[], previous: VariantInput[], saved: Saved): VariantInput[] {
  return rebuildGrid(options, previous).map((row) => {
    if (row.price !== null || row.stock !== '') return row
    const kept = matchSaved(options, saved, row.combination)
    return kept ? { combination: row.combination, price: kept.price, stock: onHandText(kept.stock) } : row
  })
}

const rowsOf = (form: ProductForm) => (form.options.length === 0 ? [{ combination: [] as string[], ...form.single }] : form.variants)

/** The saved variants no row is any more: saving removes them (ui-design *removal note*). */
export function removedVariants(form: ProductForm, saved: Saved): SavedVariant[] {
  const kept = new Set(rowsOf(form).map((row) => matchSaved(form.options, saved, row.combination)?.variantId))
  return saved.variants.filter((v) => !kept.has(v.variantId))
}

/** Whether a kept row's stock input differs from what was loaded; only then is it sent (D-4). */
export function stockChanged(input: string, saved: SavedVariant): boolean {
  if (!saved.stock) return false
  return input.trim() === '' || Number(input.trim()) !== saved.stock.onHand
}

/** The `updateMyProduct` body: the create body plus the version, kept ids, and stock only where it must be sent. */
export function toUpdateRequest(form: ProductForm, attributes: CategoryAttribute[], saved: Saved, version: number) {
  const body = toRequest(form, attributes)
  const rows = rowsOf(form)
  return {
    version,
    ...body,
    variants: body.variants.map((variant, k) => {
      const row = rows[k]!
      const kept = matchSaved(form.options, saved, row.combination)
      if (!kept) return variant
      const { stock, ...rest } = variant
      return { variantId: kept.variantId, ...rest, ...(stockChanged(row.stock, kept) ? { stock } : {}) }
    }),
  }
}

/** The version the next save is based on, and one `Idempotency-Key` per editing session (TAC-013-1, D-6). */
export interface EditSession {
  version: number
  key: string
}

export const startEdit = (version: number): EditSession => ({ version, key: crypto.randomUUID() })

/** After a save that was applied. A failed save keeps the session as it is, so a retry reuses the key. */
export const afterSave = (version: number): EditSession => startEdit(version)

/** After a reload or a status change: a new base version, the same key. */
export const rebase = (session: EditSession, version: number): EditSession => ({ ...session, version })

interface Detail {
  field: string
  code: string
  message?: string
}

export interface FailedCall {
  status: number
  code: string
  details: Detail[]
}

export type ShopPart = 'pickupAddress' | 'payout'

/** What a refused or failed change means to the screens (ui-design SCR-SEL-003 and SCR-SEL-004 *error*). */
export type ChangeProblem =
  /** `cells` keep the request's field (`variants[k].stock` or `.onHand`); `removed` names removed variants by id. */
  | { kind: 'reserved'; cells: Detail[]; removed: { variantId: string; message?: string }[] }
  | { kind: 'changed' }
  | { kind: 'unavailable' }
  | { kind: 'notReady'; missing: ShopPart[] }
  | { kind: 'notFound' }
  | { kind: 'signedOut' }
  | { kind: 'forbidden' }
  | { kind: 'invalid'; details: Detail[] }
  | { kind: 'failed'; code: string }

// These only happen when the stored product moved under the editor.
const MOVED = new Set(['catalog.variant_not_found', 'catalog.variant_combination_changed'])

const SHOP_PARTS: Record<string, ShopPart> = {
  'catalog.shop_pickup_address_missing': 'pickupAddress',
  'catalog.shop_payout_missing': 'payout',
}

function reserved(details: Detail[]): ChangeProblem {
  const cells: Detail[] = []
  const removed: { variantId: string; message?: string }[] = []
  for (const detail of details) {
    // A removed variant is not in the request, so it is addressed by its id (technical-design §3.5).
    const id = /^variants\[([0-9a-f]{8}-[0-9a-f-]{27})\]$/i.exec(detail.field)?.[1]
    if (id) removed.push({ variantId: id, message: detail.message })
    else cells.push(detail)
  }
  return { kind: 'reserved', cells, removed }
}

export function changeProblem({ status, code, details }: FailedCall): ChangeProblem {
  if (status === 401) return { kind: 'signedOut' }
  if (status === 403) return { kind: 'forbidden' }
  if (status === 404) return { kind: 'notFound' }
  if (status === 503) return { kind: 'unavailable' }
  if (status === 409 && code === 'catalog.product_changed') return { kind: 'changed' }
  if (status === 409 && code === 'catalog.stock_reserved') return reserved(details)
  if (status === 409 && code === 'catalog.shop_not_ready') return { kind: 'notReady', missing: details.flatMap((d) => SHOP_PARTS[d.code] ?? []) }
  if (status === 400) return details.some((d) => MOVED.has(d.code)) ? { kind: 'changed' } : { kind: 'invalid', details }
  return { kind: 'failed', code }
}
