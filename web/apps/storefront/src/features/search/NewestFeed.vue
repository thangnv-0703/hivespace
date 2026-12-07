<script setup lang="ts">
// The home page's newest products with "Load more" (FR-SRCH-012).
import { Alert, Button } from '@hivespace/ui'
import { Package } from '@lucide/vue'
import { onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import LoadMore from './LoadMore.vue'
import ResultCard from './ResultCard.vue'
import SkeletonCards from './SkeletonCards.vue'
import { useProductPages } from './useProductPages'

const { t } = useI18n()
const { items, total, status, more, hasMore, load, loadMore, reload } = useProductPages()
const grid = 'grid grid-cols-2 gap-3 sm:grid-cols-3 md:grid-cols-4 md:gap-4 lg:grid-cols-5 xl:grid-cols-6'

onMounted(() => load({ sort: 'newest' }))
</script>

<template>
  <section>
    <h2 class="mb-4 text-xl font-semibold">{{ t('home.newArrivals') }}</h2>
    <div v-if="status === 'loading'" :class="grid"><SkeletonCards /></div>
    <Alert v-else-if="status !== 'ready'" variant="error" :title="t('home.productsFailed')">
      <template #action><Button variant="secondary" @click="reload">{{ t('common.retry') }}</Button></template>
    </Alert>
    <div v-else-if="items.length === 0" class="flex flex-col items-center py-12 text-center" data-testid="feed-empty">
      <Package class="size-12 text-text-muted" aria-hidden="true" />
      <p class="mt-4 text-md font-medium">{{ t('home.emptyTitle') }}</p>
      <p class="mt-1 text-sm text-text-muted">{{ t('home.emptyMessage') }}</p>
    </div>
    <template v-else>
      <ul :class="grid">
        <li v-for="item in items" :key="item.productId"><ResultCard :item="item" /></li>
      </ul>
      <LoadMore
        :shown="items.length"
        :total="total ?? items.length"
        :has-more="hasMore"
        :status="more"
        :failed-title="t('home.productsFailed')"
        @more="loadMore"
      />
    </template>
  </section>
</template>
