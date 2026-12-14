<script setup lang="ts">
// SCR-STF-004: a shop's public page. The profile is this feature's; the product list arrives in the `products` slot from
// the search feature (app/ShopRoute.vue wires them, as app/HomeRoute.vue does). Both load at once and neither waits for the
// other (technical-design §5.4).
import { Alert, Button, ErrorPage, Skeleton } from '@hivespace/ui'
import { RefreshCw } from '@lucide/vue'
import { onBeforeUnmount, ref, watch, watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { fetchShop, type PublicShop } from '../api'
import ShopHeader from '../components/ShopHeader.vue'

const props = defineProps<{
  shopId: string
  /** A number once known, `undefined` while the products load, `null` when they failed. */
  productCount?: number | null
}>()
const { t } = useI18n()

const state = ref<'loading' | 'ready' | 'notFound' | 'error'>('loading')
const shop = ref<PublicShop>()
// Answers for a shop the visitor has already left are dropped.
let request = 0

async function load() {
  const mine = ++request
  state.value = 'loading'
  shop.value = undefined
  try {
    const found = await fetchShop(props.shopId)
    if (mine !== request) return
    shop.value = found ?? undefined
    state.value = found ? 'ready' : 'notFound'
  } catch {
    if (mine === request) state.value = 'error'
  }
}
watch(() => props.shopId, load, { immediate: true })

watchEffect(() => {
  document.title = shop.value ? `${shop.value.name} | HiveSpace` : 'HiveSpace'
})
onBeforeUnmount(() => (document.title = 'HiveSpace'))
</script>

<template>
  <ErrorPage
    v-if="state === 'notFound'"
    code="404"
    :title="t('shop.notAvailable.title')"
    :message="t('shop.notAvailable.message')"
    :action-label="t('errors.backHome')"
    action-href="/"
  />

  <Alert v-else-if="state === 'error'" variant="error" :title="t('shop.loadFailed.title')" :message="t('shop.loadFailed.message')">
    <template #action>
      <Button variant="secondary" :start-icon="RefreshCw" @click="load">{{ t('common.retry') }}</Button>
    </template>
  </Alert>

  <div v-else class="space-y-6 md:space-y-8">
    <ShopHeader v-if="shop" :shop="shop" :product-count="productCount" />
    <section v-else class="overflow-hidden rounded-xl border border-border-default bg-bg-surface shadow-sm" :aria-busy="true" data-testid="shop-header-loading">
      <div class="h-24 bg-brand-500 md:h-40" aria-hidden="true" />
      <div class="space-y-3 px-4 pb-4 md:px-6 md:pb-6">
        <Skeleton class="-mt-8 size-16 rounded-full border-4 border-bg-surface" />
        <Skeleton class="h-7.5 w-60 max-w-full" />
        <Skeleton class="h-5 w-80 max-w-full" />
      </div>
    </section>
    <slot name="products" />
  </div>
</template>
