// SCR-SEL-003 keeps its page, search and filter in the route query, so back and reload keep the view (FEAT-013 §5.8).

export const LIST_FILTERS = ['all', 'active', 'inactive', 'out_of_stock'] as const
export type ListFilter = (typeof LIST_FILTERS)[number]

export const PAGE_SIZE = 20
export const SEARCH_MAX = 120

export interface ListState {
  page: number
  q: string
  status: ListFilter
}

const text = (value: unknown) => (typeof value === 'string' ? value : '')

/** Reads the route query; a value the server would refuse falls back to its default (ui-design *error*, `400`). */
export function parseListQuery(query: Record<string, unknown>): ListState {
  const page = /^[1-9]\d{0,6}$/.test(text(query.page)) ? Number(query.page) : 1
  const status = LIST_FILTERS.find((f) => f === query.status) ?? 'all'
  return { page, q: [...text(query.q).trim()].slice(0, SEARCH_MAX).join(''), status }
}

/** The route query for a state, without the defaults. */
export function toListQuery({ page, q, status }: ListState): Record<string, string> {
  return {
    ...(page > 1 ? { page: String(page) } : {}),
    ...(q ? { q } : {}),
    ...(status !== 'all' ? { status } : {}),
  }
}

let last = ''

/** The list as the seller last saw it, so the editor's breadcrumb leads back there. */
export const rememberListUrl = (url: string) => {
  last = url
}
export const lastListUrl = () => last || '/products'
