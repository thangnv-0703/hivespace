<script setup lang="ts">
// SCR-SEL-003 (FEAT-013; ui-design SCR-SEL-003): the seller's own products, 20 a page, with search, a status filter and the
// row actions. The page, search and filter live in the route query.
import { formatMoney } from '@hivespace/core'
import { Alert, Badge, Button, Card, DropdownMenu, Input, PageHeader, Pagination, Skeleton, Spinner, Table, Tabs, useModal, type MenuItem, type TableColumn } from '@hivespace/ui'
import { Ellipsis, ExternalLink, Eye, EyeOff, Package, Pencil, Plus, Search, SearchX, X } from '@lucide/vue'
import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute, useRouter } from 'vue-router'

import { loadProducts, type ProductStatus, type ProductSummary, type ProductSummaryPage } from './api'
import { LIST_FILTERS, PAGE_SIZE, SEARCH_MAX, parseListQuery, rememberListUrl, toListQuery, type ListFilter, type ListState } from './listQuery'
import { changeProblem, type ShopPart } from './model'
import QuickStockModal from './QuickStockModal.vue'
import { useProductActions } from './useProductActions'

const SEARCH_DELAY = 300
// The storefront is another host (ADR-0027), so its link is a full navigation.
const storefrontOrigin = import.meta.env.VITE_STOREFRONT_ORIGIN ?? 'http://localhost:5080'

const { t, locale } = useI18n()
const route = useRoute()
const router = useRouter()
const { openModal } = useModal()
const { leftTheSession, changeStatus } = useProductActions()

const lang = computed(() => (locale.value === 'en' ? 'en' : 'vi') as 'vi' | 'en')
const number = (n: number) => new Intl.NumberFormat(lang.value === 'en' ? 'en-US' : 'vi-VN').format(n)
const money = (amount: number) => formatMoney({ amount, currency: 'VND' }, lang.value)
const priceOf = ({ priceRange: { min, max } }: ProductSummary) => (min.amount === max.amount ? money(min.amount) : `${money(min.amount)} – ${money(max.amount)}`)
const categoryOf = (row: ProductSummary) => (lang.value === 'en' ? row.category.name.en : row.category.name.vi)

const state = computed(() => parseListQuery(route.query))
const data = ref<ProductSummaryPage | null>(null)
const loading = ref(true)
/** Why the last load failed: the out-of-stock filter has its own message (TAC-013-5). */
const failure = ref<{ code: string; stockFilter: boolean } | null>(null)
const notice = ref<{ kind: 'notReady'; missing: ShopPart[] } | { kind: 'failed'; title: string } | null>(null)
const busyRows = ref<string[]>([])
const search = ref('')

const rows = computed(() => data.value?.items ?? [])
const total = computed(() => data.value?.page.total ?? 0)
const pages = computed(() => Math.max(1, Math.ceil(total.value / PAGE_SIZE)))
const filtered = computed(() => state.value.q !== '' || state.value.status !== 'all')
const noProducts = computed(() => !loading.value && !failure.value && data.value !== null && total.value === 0 && !filtered.value)
const emptyPage = computed(() => !loading.value && !failure.value && data.value !== null && rows.value.length === 0)
const stockUnknown = computed(() => rows.value.some((r) => r.availableStock === null))
const range = computed(() => {
  const from = (state.value.page - 1) * PAGE_SIZE + 1
  return { from: number(from), to: number(from + rows.value.length - 1), total: number(total.value) }
})

const tabs = computed(() => LIST_FILTERS.map((value) => ({ value, label: t(`products.list.filters.${value}`) })))
const columns = computed<TableColumn[]>(() => [
  { key: 'product', label: t('products.list.columns.product'), class: 'min-w-70' },
  { key: 'status', label: t('products.list.columns.status'), class: 'w-30' },
  { key: 'price', label: t('products.list.columns.price'), align: 'right', class: 'w-50' },
  { key: 'stock', label: t('products.list.columns.stock'), align: 'right', class: 'w-35' },
  { key: 'variants', label: t('products.list.columns.variants'), align: 'right', class: 'w-24' },
  { key: 'actions', label: t('products.list.columns.actions'), align: 'right', class: 'w-35', hideLabel: true },
])

// ---- loading ----

let sequence = 0
async function load() {
  const current = ++sequence
  loading.value = true
  const { page, q, status } = state.value
  const result = await loadProducts({ page, status, ...(q ? { q } : {}) })
  // A slower, older answer must not replace a newer one.
  if (current !== sequence) return
  if (result.ok) {
    data.value = result.data
    failure.value = null
    loading.value = false
    return
  }
  const problem = changeProblem(result.failure)
  if (await leftTheSession(problem, route.fullPath)) return
  loading.value = false
  // The server refused the query: fall back to the default view rather than show an error.
  if (problem.kind === 'invalid' && route.fullPath !== '/products') {
    await router.replace('/products')
    return
  }
  data.value = null
  failure.value = { code: result.failure.code, stockFilter: problem.kind === 'unavailable' && status === 'out_of_stock' }
}

watch(
  () => (route.name === 'product-list' || route.path === '/products' ? JSON.stringify(route.query) : null),
  (query) => {
    if (query === null) return
    rememberListUrl(route.fullPath)
    // A hand-edited value the server would refuse is dropped from the address first (ui-design *error*, `400`).
    const wanted = toListQuery(state.value)
    const given = route.query
    if (Object.keys(given).some((key) => given[key] !== wanted[key])) {
      void router.replace({ path: '/products', query: wanted })
      return
    }
    if (state.value.q !== search.value.trim()) search.value = state.value.q
    void load()
  },
  { immediate: true },
)

// ---- filters ----

const go = (changes: Partial<ListState>) => router.push({ path: '/products', query: toListQuery({ ...state.value, ...changes }) })

let timer: ReturnType<typeof setTimeout> | undefined
function applySearch() {
  clearTimeout(timer)
  const q = search.value.trim()
  // No history entry per keystroke.
  if (q !== state.value.q) void router.replace({ path: '/products', query: toListQuery({ ...state.value, q, page: 1 }) })
}
function setSearch(value: string) {
  search.value = value
  clearTimeout(timer)
  timer = setTimeout(applySearch, SEARCH_DELAY)
}
function clearSearch() {
  search.value = ''
  applySearch()
}
function clearAll() {
  clearTimeout(timer)
  search.value = ''
  void go({ q: '', status: 'all', page: 1 })
}
onBeforeUnmount(() => clearTimeout(timer))
onMounted(() => document.querySelector<HTMLElement>('h1')?.focus())

// ---- row actions ----

async function openStock(row: ProductSummary) {
  const saved = await openModal<boolean>(QuickStockModal, { productId: row.productId, title: row.title })
  if (saved) {
    notice.value = null
    await load()
  }
}

async function setStatus(row: ProductSummary, status: ProductStatus) {
  const outcome = await changeStatus(row, status, { returnUrl: route.fullPath, onStart: () => busyRows.value.push(row.productId) })
  busyRows.value = busyRows.value.filter((id) => id !== row.productId)
  if (!outcome) return
  if (outcome.ok) notice.value = null
  else if (outcome.problem.kind === 'notReady') {
    notice.value = { kind: 'notReady', missing: outcome.problem.missing }
    return
  } else notice.value = { kind: 'failed', title: row.title }
  await load()
}

const actions = (row: ProductSummary): MenuItem[] => [
  { label: t('products.list.edit'), icon: Pencil, to: `/products/${row.productId}` },
  ...(row.status === 'active'
    ? [{ label: t('products.list.viewOnStorefront'), icon: ExternalLink, onClick: () => void globalThis.open(`${storefrontOrigin}/products/${row.productId}`, '_blank', 'noopener') }]
    : []),
  row.status === 'active'
    ? { label: t('products.status.deactivate'), icon: EyeOff, onClick: () => void setStatus(row, 'inactive') }
    : { label: t('products.status.reactivate'), icon: Eye, onClick: () => void setStatus(row, 'active') },
]
const rowKey = (row: ProductSummary) => row.productId
</script>

<template>
  <PageHeader
    :title="t('products.crumb')"
    :nav-label="t('common.breadcrumb')"
    :crumbs="[{ label: t('common.home'), to: '/' }, { label: t('products.crumb') }]"
  >
    <template #actions>
      <Button class="w-full sm:w-auto" :start-icon="Plus" data-testid="create-product" @click="router.push('/products/new')">{{ t('products.list.create') }}</Button>
    </template>
  </PageHeader>

  <!-- One notice at a time. -->
  <Alert v-if="notice?.kind === 'notReady'" variant="warning" class="mb-4" :title="t('products.status.notReadyList')" data-testid="list-not-ready">
    <template #action>
      <p class="text-text-secondary">
        {{ t('products.notReady.missing', { parts: notice.missing.map((p) => t(`products.notReady.${p}`)).join(', ') }) }}
      </p>
      <div class="mt-1 flex flex-wrap items-center gap-3">
        <RouterLink to="/settings/pickup-payout" class="font-medium text-text-link underline underline-offset-2" data-testid="not-ready-link">{{
          t('products.notReady.link')
        }}</RouterLink>
        <Button variant="ghost" size="sm" data-testid="dismiss-notice" @click="notice = null">{{ t('products.list.dismiss') }}</Button>
      </div>
    </template>
  </Alert>
  <Alert v-else-if="notice?.kind === 'failed'" variant="error" class="mb-4" :title="t('products.list.actionFailed', { title: notice.title })" data-testid="action-failed" />
  <Alert v-else-if="stockUnknown" variant="info" class="mb-4" :title="t('products.list.stockUnknownNotice')" data-testid="stock-unknown-notice" />

  <Card flush>
    <div v-if="!noProducts" class="flex flex-col gap-3 border-b border-border-default p-4 md:flex-row md:items-center md:justify-between">
      <Tabs
        class="overflow-x-auto"
        :options="tabs"
        :model-value="state.status"
        :label="t('products.list.columns.status')"
        @update:model-value="(v: string) => go({ status: v as ListFilter, page: 1 })"
      />
      <form class="w-full md:w-72" role="search" @submit.prevent="applySearch">
        <Input
          :model-value="search"
          type="search"
          class="lg:min-h-9"
          :placeholder="t('products.list.searchPlaceholder')"
          :aria-label="t('products.list.searchLabel')"
          :maxlength="SEARCH_MAX"
          data-testid="search"
          @update:model-value="setSearch"
        >
          <template #prepend><Search class="size-4" aria-hidden="true" /></template>
          <template v-if="search" #append>
            <Button variant="ghost" size="sm" icon-only :start-icon="X" :aria-label="t('products.list.clearSearch')" data-testid="clear-search" @click="clearSearch" />
          </template>
        </Input>
      </form>
    </div>

    <!-- First load: rows in the shape of the table. A refetch keeps the old rows, dimmed. -->
    <div v-if="loading && !data" class="space-y-4 p-4" aria-busy="true" data-testid="list-loading">
      <div v-for="n in 5" :key="n" class="flex items-center gap-4">
        <div class="flex-1 space-y-2">
          <Skeleton class="h-4 w-3/5" />
          <Skeleton class="h-3 w-1/3" />
        </div>
        <Skeleton class="h-6 w-16" />
        <Skeleton class="h-4 w-32" />
        <Skeleton class="h-4 w-12" />
      </div>
    </div>

    <div v-else-if="failure" class="p-4">
      <Alert
        variant="error"
        :title="failure.stockFilter ? t('products.list.stockFilterUnavailable') : t('products.list.loadFailed')"
        :message="failure.stockFilter ? undefined : t('products.errors.support', { code: failure.code })"
        data-testid="list-error"
      >
        <template #action>
          <Button variant="secondary" size="sm" data-testid="list-retry" @click="load">{{ t('products.picker.retry') }}</Button>
        </template>
      </Alert>
    </div>

    <div v-else-if="noProducts" class="flex flex-col items-center gap-3 px-4 py-12 text-center" data-testid="no-products">
      <Package class="size-12 text-text-muted" aria-hidden="true" />
      <h2 class="text-md font-medium text-text-primary">{{ t('products.list.empty.title') }}</h2>
      <p class="text-sm text-text-muted">{{ t('products.list.empty.body') }}</p>
      <Button :start-icon="Plus" data-testid="empty-create" @click="router.push('/products/new')">{{ t('products.list.create') }}</Button>
    </div>

    <div v-else-if="emptyPage" class="flex flex-col items-center gap-3 px-4 py-12 text-center" data-testid="filtered-empty">
      <SearchX class="size-12 text-text-muted" aria-hidden="true" />
      <h2 class="text-md font-medium text-text-primary">{{ t('products.list.noMatch.title') }}</h2>
      <template v-if="total > 0">
        <p class="text-sm text-text-muted">{{ t('products.list.noMatch.emptyPage') }}</p>
        <Button variant="secondary" data-testid="first-page" @click="go({ page: 1 })">{{ t('products.list.noMatch.firstPage') }}</Button>
      </template>
      <template v-else>
        <p class="text-sm text-text-muted">
          {{
            state.q
              ? t('products.list.noMatch.query', { q: state.q, filter: t(`products.list.filters.${state.status}`) })
              : t('products.list.noMatch.filter', { filter: t(`products.list.filters.${state.status}`) })
          }}
        </p>
        <Button variant="secondary" data-testid="clear-filters" @click="clearAll">{{ t('products.list.noMatch.clear') }}</Button>
      </template>
    </div>

    <div v-else role="tabpanel">
      <Table
        :columns="columns"
        :rows="rows"
        :row-key="rowKey"
        :caption="t('products.list.caption', { page: number(state.page), pages: number(pages) })"
        :busy="loading"
      >
        <template #cell-product="{ row }">
          <RouterLink :to="`/products/${row.productId}`" class="text-sm font-medium text-text-primary hover:text-text-link">{{ row.title }}</RouterLink>
          <p class="text-xs text-text-muted" data-testid="row-category">{{ categoryOf(row) }}</p>
        </template>
        <template #cell-status="{ row }">
          <Badge :tone="row.status === 'active' ? 'success' : 'neutral'" size="sm" data-testid="row-status">{{ t(`products.status.${row.status}`) }}</Badge>
        </template>
        <template #cell-price="{ row }">
          <span class="whitespace-nowrap tabular-nums text-text-primary" data-testid="row-price">{{ priceOf(row) }}</span>
        </template>
        <template #cell-stock="{ row }">
          <span class="whitespace-nowrap tabular-nums text-text-primary" data-testid="row-stock">
            <template v-if="row.availableStock === null"><span aria-hidden="true">—</span><span class="sr-only">{{ t('products.list.unknown') }}</span></template>
            <template v-else>{{ number(row.availableStock) }}</template>
          </span>
          <Badge v-if="row.availableStock === 0" tone="warning" size="sm" class="ml-2">{{ t('products.list.filters.out_of_stock') }}</Badge>
        </template>
        <template #cell-variants="{ row }">
          <span class="tabular-nums text-text-primary" data-testid="row-variants">{{ number(row.variantCount) }}</span>
        </template>
        <template #cell-actions="{ row }">
          <div class="flex items-center justify-end gap-2">
            <Button
              variant="secondary"
              size="sm"
              :start-icon="Package"
              :disabled="busyRows.includes(row.productId)"
              :aria-label="t('products.list.stockFor', { title: row.title })"
              data-testid="row-set-stock"
              @click="openStock(row)"
              >{{ t('products.list.stockButton') }}</Button
            >
            <span v-if="busyRows.includes(row.productId)" class="inline-flex size-9 items-center justify-center"><Spinner size="sm" /></span>
            <DropdownMenu v-else :items="actions(row)" :link-as="RouterLink" :label="t('products.list.moreFor', { title: row.title })">
              <template #icon><Ellipsis class="size-5" aria-hidden="true" /></template>
            </DropdownMenu>
          </div>
        </template>
        <template #card="{ row }">
          <div class="space-y-2">
            <div class="flex items-start justify-between gap-3">
              <RouterLink :to="`/products/${row.productId}`" class="text-sm font-medium text-text-primary">{{ row.title }}</RouterLink>
              <Badge :tone="row.status === 'active' ? 'success' : 'neutral'" size="sm">{{ t(`products.status.${row.status}`) }}</Badge>
            </div>
            <p class="text-xs text-text-muted">{{ categoryOf(row) }}</p>
            <dl class="grid grid-cols-2 gap-1 text-sm">
              <dt class="text-text-muted">{{ t('products.list.columns.price') }}</dt>
              <dd class="text-right tabular-nums text-text-primary">{{ priceOf(row) }}</dd>
              <dt class="text-text-muted">{{ t('products.list.columns.stock') }}</dt>
              <dd class="text-right tabular-nums text-text-primary">
                {{ row.availableStock === null ? '—' : number(row.availableStock) }}
                <Badge v-if="row.availableStock === 0" tone="warning" size="sm" class="ml-1">{{ t('products.list.filters.out_of_stock') }}</Badge>
              </dd>
              <dt class="text-text-muted">{{ t('products.list.columns.variants') }}</dt>
              <dd class="text-right tabular-nums text-text-primary">{{ number(row.variantCount) }}</dd>
            </dl>
            <div class="flex items-center justify-end gap-2">
              <Button
                variant="secondary"
                :disabled="busyRows.includes(row.productId)"
                :aria-label="t('products.list.stockFor', { title: row.title })"
                data-testid="row-set-stock" @click="openStock(row)"
                >{{ t('products.list.stockButton') }}</Button
              >
              <Spinner v-if="busyRows.includes(row.productId)" size="sm" />
              <DropdownMenu v-else :items="actions(row)" :link-as="RouterLink" :label="t('products.list.moreFor', { title: row.title })">
                <template #icon><Ellipsis class="size-5" aria-hidden="true" /></template>
              </DropdownMenu>
            </div>
          </div>
        </template>
      </Table>
      <div class="flex flex-col gap-3 border-t border-border-default p-4 sm:flex-row sm:items-center sm:justify-between">
        <p class="text-sm text-text-muted" aria-live="polite" data-testid="showing">{{ t('products.list.showing', range) }}</p>
        <Pagination
          v-if="pages > 1"
          :current-page="state.page"
          :total-pages="pages"
          :labels="{ nav: t('products.list.pages'), previous: t('products.list.previous'), next: t('products.list.next') }"
          @update:current-page="(page: number) => go({ page })"
        />
      </div>
    </div>
  </Card>
</template>
