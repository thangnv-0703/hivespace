<script setup lang="ts">
// A shop's Active products on SCR-STF-004 (FR-SHOP-012): a sort control, the grid, "Load more" and the empty and error states.
// The sort lives in the URL as `?sort=price_asc|price_desc`, replaced and never pushed; the page number is never in it (AC-011-2.7).
import { Alert, Button, Select } from '@hivespace/ui'
import { Package } from '@lucide/vue'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { useRoute, useRouter } from 'vue-router'
import LoadMore from '../LoadMore.vue'
import ResultCard from '../ResultCard.vue'
import { parseShopSort, SHOP_SORTS, type ShopSort } from '../searchQuery'
import SkeletonCards from '../SkeletonCards.vue'
import { useProductPages } from '../useProductPages'

const props = defineProps<{ shopId: string }>()
/** A number once the list is known, `undefined` while it loads, `null` when it failed. */
const emit = defineEmits<{ total: [total: number | null | undefined] }>()

const route = useRoute()
const router = useRouter()
const { t } = useI18n()
const { items, total, status, more, hasMore, load, loadMore, reload } = useProductPages()

const sort = computed(() => parseShopSort(route.query))
const labelled = computed(() => SHOP_SORTS.map((value) => ({ value, label: t(`search.sort.${value}`) })))
// The control stays while a re-sort loads, so it keeps its focus (ui-design "default").
const shown = ref(false)
const grid = 'grid grid-cols-2 gap-3 sm:grid-cols-3 md:grid-cols-4 md:gap-4 lg:grid-cols-5 xl:grid-cols-6'

let loadedShop: string | undefined
watch(
  () => [route.name, props.shopId, route.query.sort] as const,
  ([, , raw]) => {
    // This page stays mounted for a moment while the router moves elsewhere.
    if (route.name !== 'shop') return
    // A hand-edited link: drop what the page could not have written, without a message.
    if (raw !== undefined && raw !== sort.value) {
      void router.replace({ query: sort.value ? { sort: sort.value } : {} })
      return
    }
    if (loadedShop !== props.shopId) {
      loadedShop = props.shopId
      shown.value = false
      emit('total', undefined)
    }
    void load({ shopId: props.shopId, sort: sort.value })
  },
  { immediate: true },
)

watch(status, (current) => {
  if (current === 'ready') {
    emit('total', total.value ?? items.value.length)
    shown.value = (total.value ?? 0) > 0
  } else if (current === 'error' || current === 'notFound' || current === 'priceRangeInvalid') {
    emit('total', null)
  }
})

const failed = computed(() => status.value !== 'ready' && status.value !== 'loading')
const empty = computed(() => status.value === 'ready' && items.value.length === 0)
const showSort = computed(() => shown.value && !empty.value)

function chooseSort(value: string) {
  const next = value as ShopSort
  void router.replace({ query: next === 'newest' ? {} : { sort: next } })
}
</script>

<template>
  <section>
    <div class="mb-4 flex min-h-11 items-center justify-between gap-3">
      <h2 class="text-xl font-semibold text-text-primary">{{ t('search.shop.products') }}</h2>
      <label v-if="showSort" class="flex items-center gap-2 text-sm text-text-secondary">
        <span class="sr-only whitespace-nowrap sm:not-sr-only">{{ t('search.sortBy') }}</span>
        <div class="w-44 sm:w-52">
          <Select :model-value="sort ?? 'newest'" :options="labelled" :aria-label="t('search.sortBy')" @update:model-value="chooseSort" />
        </div>
      </label>
    </div>

    <div v-if="status === 'loading'" :class="grid" :aria-busy="true"><SkeletonCards /></div>
    <Alert v-else-if="failed" variant="error" :title="t('search.shop.failed')">
      <template #action><Button variant="secondary" @click="reload">{{ t('common.retry') }}</Button></template>
    </Alert>
    <div v-else-if="empty" class="flex flex-col items-center py-12 text-center" data-testid="shop-empty">
      <Package class="size-12 text-text-muted" aria-hidden="true" />
      <p class="mt-4 text-md font-medium">{{ t('search.shop.emptyTitle') }}</p>
      <p class="mt-1 text-sm text-text-muted">{{ t('search.shop.emptyMessage') }}</p>
      <Button variant="secondary" class="mt-6" @click="router.push('/')">{{ t('search.shop.home') }}</Button>
    </div>
    <template v-else>
      <ul :class="grid">
        <li v-for="item in items" :key="item.productId"><ResultCard :item="item" hide-shop /></li>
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
  </section>
</template>
