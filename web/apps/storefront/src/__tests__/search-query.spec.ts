import { describe, expect, it } from 'vitest'

import {
  categoryLocation,
  isCanonical,
  keywordLocation,
  parseCategoryId,
  parseSearch,
  priceRangeInvalid,
  sortOptions,
  toQuery,
  type SearchState,
} from '../features/search/searchQuery'

describe('keyword box (AC-018-2.7)', () => {
  it('goes nowhere for blank or spaces-only input', () => {
    expect(keywordLocation('')).toBeNull()
    expect(keywordLocation('    ')).toBeNull()
  })

  it('searches the trimmed text, dropping earlier filters', () => {
    expect(keywordLocation('  áo khoác ')).toEqual({ name: 'search', query: { q: 'áo khoác' } })
  })

  it('ignores a blank q in a link', () => {
    expect(parseSearch({ q: '   ' })).toEqual({})
  })
})

describe('price range (AC-018-4.6, BR-018-9)', () => {
  it('rejects a minimum above the maximum before any request', () => {
    expect(priceRangeInvalid(300000, 200000)).toBe(true)
    expect(priceRangeInvalid(200000, 200000)).toBe(false)
    expect(priceRangeInvalid(300000, undefined)).toBe(false)
  })

  it('drops an invalid or non-integer range from a link', () => {
    expect(parseSearch({ minPrice: '300000', maxPrice: '200000' })).toEqual({})
    expect(parseSearch({ minPrice: '-1', maxPrice: '1.5' })).toEqual({})
    expect(parseSearch({ minPrice: '0', maxPrice: 'x' })).toEqual({ minPrice: 0 })
  })
})

describe('state in the URL (AC-018-6.2, BR-018-12)', () => {
  it.each<[string, SearchState]>([
    ['keyword', { q: 'ao khoac', minPrice: 100000, maxPrice: 300000, sort: 'price_asc' }],
    ['browse', { categoryId: 915, maxPrice: 300000, sort: 'price_desc' }],
    ['all products', { sort: 'price_asc' }],
    ['nothing set', {}],
  ])('round-trips a %s search', (_, state) => {
    expect(parseSearch(toQuery(state), state.categoryId)).toEqual(state)
    expect(isCanonical(toQuery(state), state)).toBe(true)
  })

  it('never stores the page', () => {
    const state = parseSearch({ q: 'áo', page: '3' })
    expect(toQuery(state)).toEqual({ q: 'áo' })
    expect(isCanonical({ q: 'áo', page: '3' }, state)).toBe(false)
  })

  it('leaves the default sort out and drops relevance without a keyword', () => {
    expect(parseSearch({ q: 'áo', sort: 'relevance' })).toEqual({ q: 'áo' })
    expect(parseSearch({ q: 'áo', sort: 'newest' })).toEqual({ q: 'áo', sort: 'newest' })
    expect(parseSearch({ sort: 'relevance' })).toEqual({})
    expect(parseSearch({ sort: 'popular' })).toEqual({})
    expect(sortOptions({})).toEqual(['newest', 'price_asc', 'price_desc'])
    expect(sortOptions({ q: 'áo' })).toContain('relevance')
  })

  it('takes the category from the path, not a keyword', () => {
    expect(parseSearch({ q: 'áo' }, 915)).toEqual({ categoryId: 915 })
    expect(parseCategoryId('915')).toBe(915)
    expect(parseCategoryId('abc')).toBeNull()
  })

  it('accepts every category id the API accepts (int32), and nothing larger', () => {
    expect(parseCategoryId('2147483647')).toBe(2147483647)
    expect(parseCategoryId('1000000000')).toBe(1000000000)
    expect(parseCategoryId('2147483648')).toBeNull()
    expect(parseCategoryId('99999999999')).toBeNull()
  })

  it('keeps price and sort when moving between categories (AC-018-3.6)', () => {
    expect(categoryLocation(12, { categoryId: 1, minPrice: 5, sort: 'price_asc' })).toEqual({
      name: 'category',
      params: { categoryId: '12' },
      query: { minPrice: '5', sort: 'price_asc' },
    })
  })
})
