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

/** The client checks of ui-design SCR-SEL-004 *error*, in form order, mirroring technical-design §3.2. */
export function checkForm(form: ProductForm, attributes: CategoryAttribute[]): Problem[] {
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
  const stock = (field: string, value: string) => {
    const n = Number(value.trim())
    if (value.trim() === '' || !Number.isInteger(n) || n < 0 || n > LIMITS.stockMax) problems.push({ field, key: 'stockRange', args: { max: LIMITS.stockMax } })
  }
  if (form.options.length === 0) {
    price('variants[0].price', form.single.price)
    stock('variants[0].stock', form.single.stock)
  } else if (gridSize(form.options) <= LIMITS.variants) {
    form.variants.forEach((v, k) => {
      price(`variants[${k}].price`, v.price)
      stock(`variants[${k}].stock`, v.stock)
    })
  }
  return problems
}
