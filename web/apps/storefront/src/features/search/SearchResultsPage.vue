<script setup lang="ts">
// SCR-STF-002: keyword results, category browse and all products (ui-design FEAT-018). The URL is the state: filters and
// the sort replace it, and the page number is never in it (BR-018-12).
import { formatMoney } from '@hivespace/core'
import { Alert, Breadcrumb, Button, Card, CategoryTree, FilterChips, Select, Skeleton, useModal, type Crumb } from '@hivespace/ui'
import { FolderX, SearchX, SlidersHorizontal } from '@lucide/vue'
import { computed, onBeforeUnmount, watch, watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute, useRouter } from 'vue-router'
import { CURRENCY, fetchChildCategories, type ChildCategory } from './api'
import FilterSheet from './FilterSheet.vue'
import LoadMore from './LoadMore.vue'
import PriceFilter, { type PriceBounds } from './PriceFilter.vue'
import ResultCard from './ResultCard.vue'
import SkeletonCards from './SkeletonCards.vue'
import { categoryLocation, defaultSort, isCanonical, parseCategoryId, parseSearch, sortOptions, toQuery, type SearchState, type Sort } from './searchQuery'
import { useProductPages } from './useProductPages'

const route = useRoute()
const router = useRouter()
const { t, locale } = useI18n()
const { openModal } = useModal()
const { items, total, category, status, more, hasMore, load, loadMore, reload } = useProductPages()

const browsing = computed(() => route.name === 'category')
const categoryId = computed(() => (browsing.value ? parseCategoryId(route.params.categoryId) : undefined))
const state = computed<SearchState>(() => parseSearch(route.query, categoryId.value ?? undefined))

watch(
  () => [route.name, route.params.categoryId, route.query],
  () => {
    // This page stays mounted for a moment while the router moves elsewhere.
    if (route.name !== 'search' && route.name !== 'category') return
    if (categoryId.value === null) {
      status.value = 'notFound'
      return
    }
    // A hand-edited link: drop what the page could not have written, without a message.
    if (!isCanonical(route.query, state.value)) {
      void router.replace({ query: toQuery(state.value) })
      return
    }
    void load(state.value)
  },
  { immediate: true },
)

const name = (named: { name: { vi: string; en: string } }) => (locale.value === 'en' ? named.name.en : named.name.vi)
const categoryHref = (id: number) => router.resolve(categoryLocation(id, state.value)).fullPath

const notFound = computed(() => status.value === 'notFound')
const leaf = computed(() => category.value !== undefined && category.value.children.length === 0)
const failed = computed(() => status.value === 'error' || (status.value === 'priceRangeInvalid' && items.value.length === 0))
/** A category with no sub-categories has no panel at all (BR-018-18); until the category arrives it is unknown. */
const filterable = computed(() => !browsing.value || (category.value !== undefined && !leaf.value))
const withAside = computed(() => filterable.value || (browsing.value && status.value === 'loading' && !category.value))

const title = computed(() => {
  if (browsing.value) return category.value ? name(category.value) : failed.value ? t('search.category') : ''
  return state.value.q ? t('search.keywordTitle', { q: state.value.q }) : t('search.allProducts')
})

const crumbs = computed<Crumb[]>(() => {
  const home: Crumb = { label: t('search.home'), to: '/' }
  if (browsing.value) {
    if (notFound.value) return [home]
    if (!category.value) return failed.value ? [home] : []
    return [home, ...category.value.path.map((c) => ({ label: name(c), to: categoryHref(c.id) })), { label: name(category.value) }]
  }
  return [home, { label: state.value.q ? t('search.keywordCrumb', { q: state.value.q }) : t('search.allProducts') }]
})

watchEffect(() => {
  document.title = title.value && !notFound.value ? `${title.value} | HiveSpace` : 'HiveSpace'
})
onBeforeUnmount(() => (document.title = 'HiveSpace'))

const sort = computed(() => state.value.sort ?? defaultSort(state.value))
const options = computed(() => sortOptions(state.value).map((value) => ({ value, label: t(`search.sort.${value}`) })))

function change(next: SearchState) {
  void router.replace({ query: toQuery(next) })
}
function chooseSort(value: string) {
  change({ ...state.value, sort: value === defaultSort(state.value) ? undefined : (value as Sort) })
}
function applyPrice(bounds: PriceBounds) {
  change({ ...state.value, minPrice: bounds.minPrice, maxPrice: bounds.maxPrice })
}

const priced = computed(() => state.value.minPrice !== undefined || state.value.maxPrice !== undefined)
const chips = computed(() => {
  const money = (amount: number) => formatMoney({ amount, currency: CURRENCY }, locale.value)
  const { minPrice, maxPrice } = state.value
  if (minPrice !== undefined && maxPrice !== undefined) return [{ value: 'price', label: t('search.chip.range', { min: money(minPrice), max: money(maxPrice) }) }]
  if (minPrice !== undefined) return [{ value: 'price', label: t('search.chip.from', { min: money(minPrice) }) }]
  if (maxPrice !== undefined) return [{ value: 'price', label: t('search.chip.upTo', { max: money(maxPrice) }) }]
  return []
})

async function openFilters() {
  const bounds = await openModal<PriceBounds>(FilterSheet, { minPrice: state.value.minPrice, maxPrice: state.value.maxPrice })
  if (bounds) applyPrice(bounds)
}

// Loaded levels are kept for the session.
const children = new Map<number, Promise<ChildCategory[]>>()
function loadChildren(id: number) {
  let found = children.get(id)
  if (!found) {
    found = fetchChildCategories(id)
    children.set(id, found)
    found.catch(() => children.delete(id))
  }
  return found
}

// Beside the panel there is less room than the full product grid has (design.md §4.7).
const grid = computed(() =>
  withAside.value
    ? 'grid grid-cols-2 gap-3 sm:grid-cols-3 md:grid-cols-4 md:gap-4 lg:grid-cols-3 xl:grid-cols-4 2xl:grid-cols-5'
    : 'grid grid-cols-2 gap-3 sm:grid-cols-3 md:grid-cols-4 md:gap-4 lg:grid-cols-5 xl:grid-cols-6',
)
</script>

<template>
  <div>
    <Breadcrumb v-if="crumbs.length" :crumbs="crumbs" :nav-label="t('search.breadcrumb')" :link-as="RouterLink" />
    <Skeleton v-else class="h-4 w-50" />

    <section v-if="notFound" class="flex flex-col items-center py-16 text-center">
      <FolderX class="size-12 text-text-muted" aria-hidden="true" />
      <h1 class="mt-4 text-md font-medium text-text-primary">{{ t('search.notFound.title') }}</h1>
      <p class="mt-1 text-sm text-text-muted">{{ t('search.notFound.message') }}</p>
      <Button class="mt-6" @click="router.push('/')">{{ t('errors.backHome') }}</Button>
    </section>

    <template v-else>
      <div class="mt-4 flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
        <div class="min-w-0">
          <h1 v-if="title" class="break-words text-xl font-semibold sm:text-title-sm">{{ title }}</h1>
          <Skeleton v-else class="h-8 w-60" />
          <p class="mt-1 text-sm text-text-muted" aria-live="polite" :aria-busy="status === 'loading'" data-testid="result-count">
            <template v-if="total !== undefined">{{ t('search.total', { total }) }}</template>
            <Skeleton v-else-if="status === 'loading'" class="h-4 w-20" />
          </p>
        </div>
        <div class="flex items-center gap-2">
          <Button v-if="filterable" variant="secondary" :start-icon="SlidersHorizontal" class="lg:hidden" data-testid="open-filters" @click="openFilters">
            {{ priced ? t('search.filtersCount', { count: 1 }) : t('search.filters') }}
          </Button>
          <label class="flex flex-1 items-center gap-2 text-sm text-text-secondary">
            <span class="sr-only whitespace-nowrap sm:not-sr-only">{{ t('search.sortBy') }}</span>
            <div class="flex-1 sm:w-52">
              <Select :model-value="sort" :options="options" :aria-label="t('search.sortBy')" @update:model-value="chooseSort" />
            </div>
          </label>
        </div>
      </div>

      <nav v-if="category && !leaf" :aria-label="t('search.subcategories')" class="mt-4 flex flex-wrap gap-2 lg:hidden" data-testid="subcategory-chips">
        <RouterLink
          v-for="child in category.children"
          :key="child.id"
          :to="categoryHref(child.id)"
          class="inline-flex min-h-11 items-center rounded-full border border-border-default bg-bg-surface px-4 text-sm text-text-secondary hover:bg-bg-subtle focus-visible:outline-2 focus-visible:outline-focus-ring"
        >
          {{ name(child) }}
        </RouterLink>
      </nav>

      <FilterChips
        v-if="chips.length"
        class="mt-4"
        :options="chips"
        model-value="price"
        :remove-label="(label: string) => t('search.removeFilter', { label })"
        @update:model-value="applyPrice({})"
      />

      <div :class="['mt-6', withAside ? 'lg:grid lg:grid-cols-[var(--size-panel-stf)_minmax(0,1fr)] lg:items-start lg:gap-8' : '']">
        <aside v-if="withAside" class="hidden lg:block lg:sticky lg:top-[calc(var(--size-header-stf)+60px)] lg:max-h-[calc(100vh-var(--size-header-stf)-76px)] lg:overflow-y-auto">
          <Card flush>
            <div class="space-y-6 p-4">
              <section v-if="browsing" data-testid="category-tree">
                <h2 class="mb-2 text-md font-semibold">{{ t('search.subcategories') }}</h2>
                <CategoryTree
                  v-if="category"
                  :key="category.id"
                  :nodes="category.children"
                  :label-of="name"
                  :href-of="(node: ChildCategory) => categoryHref(node.id)"
                  :load-children="loadChildren"
                  :expand-label="(label: string) => t('search.expand', { name: label })"
                  :failed-label="t('search.childrenFailed')"
                  :retry-label="t('common.retry')"
                  :link-as="RouterLink"
                />
                <div v-else class="space-y-2"><Skeleton v-for="n in 6" :key="n" class="h-6 w-full" /></div>
              </section>
              <section v-if="filterable">
                <h2 class="mb-2 text-md font-semibold">{{ t('search.priceRange') }}</h2>
                <PriceFilter :min-price="state.minPrice" :max-price="state.maxPrice" :rejected="status === 'priceRangeInvalid'" @apply="applyPrice" />
              </section>
            </div>
          </Card>
        </aside>

        <div>
          <div v-if="status === 'loading'" :class="grid"><SkeletonCards /></div>
          <Alert v-else-if="failed" variant="error" :title="t('search.failed')">
            <template #action><Button variant="secondary" @click="reload">{{ t('common.retry') }}</Button></template>
          </Alert>
          <section v-else-if="items.length === 0" class="flex flex-col items-center py-16 text-center" data-testid="no-results">
            <SearchX class="size-12 text-text-muted" aria-hidden="true" />
            <h2 class="mt-4 text-md font-medium">{{ t('search.noResults.title') }}</h2>
            <p class="mt-1 text-sm text-text-muted">{{ browsing ? t('search.noResults.browse') : t('search.noResults.keyword') }}</p>
            <Button v-if="priced" variant="secondary" class="mt-6" @click="applyPrice({})">{{ t('search.noResults.clearPrice') }}</Button>
            <Button v-else variant="secondary" class="mt-6" @click="router.push('/')">{{ t('errors.backHome') }}</Button>
          </section>
          <template v-else>
            <ul :class="grid">
              <li v-for="item in items" :key="item.productId"><ResultCard :item="item" /></li>
            </ul>
            <LoadMore
              :shown="items.length"
              :total="total ?? items.length"
              :has-more="hasMore"
              :status="more"
              :failed-title="t('search.failed')"
              @more="loadMore"
            />
          </template>
        </div>
      </div>
    </template>
  </div>
</template>
