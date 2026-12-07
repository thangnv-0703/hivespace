// "Load more" over `searchProducts`: page 1 replaces, later pages append without repeating a product (design D-5).
import { computed, ref, shallowRef } from 'vue'
import { searchProducts, type BrowsedCategory, type SearchItem, type SearchResults } from './api'
import type { SearchState } from './searchQuery'

export type PagesStatus = 'loading' | 'ready' | 'error' | 'notFound' | 'priceRangeInvalid'

export function useProductPages() {
  const items = shallowRef<SearchItem[]>([])
  const page = ref<SearchResults['page']>()
  const category = shallowRef<BrowsedCategory>()
  const status = ref<PagesStatus>('loading')
  const more = ref<'idle' | 'loading' | 'error'>('idle')
  let current: SearchState = {}
  // A newer search makes an older request's answer irrelevant.
  let generation = 0

  const total = computed(() => page.value?.total)
  const hasMore = computed(() => !!page.value && page.value.page * page.value.pageSize < page.value.total)

  async function load(state: SearchState) {
    const mine = ++generation
    // The category's name and sub-categories stay while only a filter or the sort changes.
    if (state.categoryId !== category.value?.id) category.value = undefined
    current = state
    items.value = []
    page.value = undefined
    more.value = 'idle'
    status.value = 'loading'
    try {
      const outcome = await searchProducts(state)
      if (mine !== generation) return
      if (outcome.kind !== 'ok') {
        status.value = outcome.kind
        return
      }
      items.value = outcome.results.items
      page.value = outcome.results.page
      category.value = outcome.results.category
      status.value = 'ready'
    } catch {
      if (mine === generation) status.value = 'error'
    }
  }

  async function loadMore() {
    if (more.value === 'loading' || !page.value) return
    const mine = generation
    more.value = 'loading'
    try {
      const outcome = await searchProducts(current, page.value.page + 1)
      if (mine !== generation) return
      if (outcome.kind !== 'ok') throw new Error(outcome.kind)
      const shown = new Set(items.value.map((item) => item.productId))
      items.value = [...items.value, ...outcome.results.items.filter((item) => !shown.has(item.productId))]
      page.value = outcome.results.page
      more.value = 'idle'
    } catch {
      if (mine === generation) more.value = 'error'
    }
  }

  return { items, total, category, status, more, hasMore, load, loadMore, reload: () => load(current) }
}
