// The only file in this feature that imports the generated clients (dev-standards §8.4).
// Deeper levels of the sub-category list come from Catalog's `listCategories`, called from here because features do not
// import each other.
import { listCategories } from '@hivespace/api-client/catalog'
import { client as catalogClient } from '@hivespace/api-client/catalog/client'
import {
  listTopCategories,
  searchProducts as search,
  type BrowsedCategory,
  type ChildCategory,
  type SearchItem,
  type SearchResults,
  type TopCategory,
} from '@hivespace/api-client/search'
import { client as searchClient } from '@hivespace/api-client/search/client'
import type { SearchState } from './searchQuery'

// Same origin as the page: the gateway serves the SPA and the API (ADR-0008).
const baseUrl = globalThis.location?.origin ?? ''
searchClient.setConfig({ baseUrl })
catalogClient.setConfig({ baseUrl })

export type { BrowsedCategory, ChildCategory, SearchItem, SearchResults, TopCategory }

/** The platform's only currency (FEAT-018 D-12). */
export const CURRENCY = 'VND'

/** A price range the server refused and a category it does not know are outcomes, not failures. */
export type SearchOutcome = { kind: 'ok'; results: SearchResults } | { kind: 'priceRangeInvalid' } | { kind: 'notFound' }

export async function searchProducts(state: SearchState, page = 1): Promise<SearchOutcome> {
  const priced = state.minPrice !== undefined || state.maxPrice !== undefined
  const { data, error } = await search({ query: { ...state, currency: priced ? CURRENCY : undefined, page } })
  if (data) return { kind: 'ok', results: data }
  if (error?.code === 'search.price_range_invalid') return { kind: 'priceRangeInvalid' }
  if (error?.code === 'common.not_found') return { kind: 'notFound' }
  throw new Error(error?.code ?? 'common.internal')
}

export async function fetchTopCategories(): Promise<TopCategory[]> {
  const { data, error } = await listTopCategories()
  if (!data) throw new Error(error?.code ?? 'common.internal')
  return data.items
}

export async function fetchChildCategories(parentId: number): Promise<ChildCategory[]> {
  const { data, error } = await listCategories({ query: { parentId } })
  if (!data) throw new Error(error?.code ?? 'common.internal')
  return data.items.map(({ id, name, isLeaf }) => ({ id, name, isLeaf }))
}
