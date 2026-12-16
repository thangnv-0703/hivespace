// URL ⇄ search state (technical-design §5.5, D-7). Pure: the pages and the header box share these rules.
// The page number is never part of the state, so a reload or "back" starts again from page 1 (BR-018-12).

export const SORTS = ['relevance', 'newest', 'price_asc', 'price_desc'] as const
export type Sort = (typeof SORTS)[number]

export const MAX_QUERY_LENGTH = 200

export interface SearchState {
  q?: string
  categoryId?: number
  /** One shop's products (SCR-STF-004). Sent to the API, never written to the URL. */
  shopId?: string
  minPrice?: number
  maxPrice?: number
  /** Only a sort other than the mode's default. */
  sort?: Sort
}

type QueryValue = string | null | (string | null)[] | undefined
export type Query = Record<string, QueryValue>

const first = (value: QueryValue) => (Array.isArray(value) ? value[0] : value) ?? undefined

export function defaultSort(state: SearchState): Sort {
  return state.q ? 'relevance' : 'newest'
}

/** Relevance ranks against a keyword, so it exists only with one (AC-018-3.2). */
export function sortOptions(state: SearchState): Sort[] {
  return SORTS.filter((sort) => sort !== 'relevance' || Boolean(state.q))
}

export function priceRangeInvalid(minPrice: number | undefined, maxPrice: number | undefined): boolean {
  return minPrice !== undefined && maxPrice !== undefined && minPrice > maxPrice
}

function amount(value: QueryValue): number | undefined {
  const text = first(value)
  if (!text || !/^\d+$/.test(text)) return undefined
  const number = Number(text)
  return Number.isSafeInteger(number) ? number : undefined
}

/** Category ids are int32, as in the API and the proto. */
const MAX_CATEGORY_ID = 2 ** 31 - 1

/** The id in `/categories/:categoryId`, or `null` when it cannot be a category's. */
export function parseCategoryId(param: unknown): number | null {
  if (typeof param !== 'string' || !/^\d{1,10}$/.test(param)) return null
  const id = Number(param)
  return id <= MAX_CATEGORY_ID ? id : null
}

/** Reads what a link says, dropping anything a user could not have typed into the page. */
export function parseSearch(query: Query, categoryId?: number): SearchState {
  const state: SearchState = {}
  if (categoryId === undefined) {
    const q = first(query.q)?.trim().slice(0, MAX_QUERY_LENGTH)
    if (q) state.q = q
  } else {
    state.categoryId = categoryId
  }

  const minPrice = amount(query.minPrice)
  const maxPrice = amount(query.maxPrice)
  if (!priceRangeInvalid(minPrice, maxPrice)) {
    if (minPrice !== undefined) state.minPrice = minPrice
    if (maxPrice !== undefined) state.maxPrice = maxPrice
  }

  const sort = sortOptions(state).find((option) => option === first(query.sort))
  if (sort && sort !== defaultSort(state)) state.sort = sort
  return state
}

/** The query string of a state; the category is in the path. */
export function toQuery(state: SearchState): Record<string, string> {
  const query: Record<string, string> = {}
  if (state.q) query.q = state.q
  if (state.minPrice !== undefined) query.minPrice = String(state.minPrice)
  if (state.maxPrice !== undefined) query.maxPrice = String(state.maxPrice)
  if (state.sort) query.sort = state.sort
  return query
}

/** True when the URL already says exactly this, so it need not be replaced. */
export function isCanonical(query: Query, state: SearchState): boolean {
  const canonical = toQuery(state)
  const keys = Object.keys(query)
  return keys.length === Object.keys(canonical).length && keys.every((key) => query[key] === canonical[key])
}

/** Where the header box goes: nowhere for blank input (AC-018-2.7), else a fresh search without old filters. */
export function keywordLocation(text: string): { name: 'search'; query: { q: string } } | null {
  const q = text.trim().slice(0, MAX_QUERY_LENGTH)
  return q ? { name: 'search', query: { q } } : null
}

export function categoryLocation(categoryId: number, state: SearchState = {}) {
  // Moving to another category keeps price and sort (AC-018-3.6).
  const query = toQuery({ minPrice: state.minPrice, maxPrice: state.maxPrice, sort: state.q ? undefined : state.sort })
  return { name: 'category' as const, params: { categoryId: String(categoryId) }, query }
}

/** The sorts a shop's page offers. "Newest" is the default and leaves no parameter (AC-011-2.7). */
export const SHOP_SORTS = ['newest', 'price_asc', 'price_desc'] as const
export type ShopSort = (typeof SHOP_SORTS)[number]

/** The `?sort=` of a shop's page: a price order, or nothing for "newest" and for anything a user could not have chosen. */
export function parseShopSort(query: Query): Exclude<ShopSort, 'newest'> | undefined {
  const value = first(query.sort)
  return value === 'price_asc' || value === 'price_desc' ? value : undefined
}
