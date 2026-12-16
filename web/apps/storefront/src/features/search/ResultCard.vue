<script setup lang="ts">
// Maps a search result to the shared ProductCard (ui-design "Cross-screen decisions").
import { formatMoney } from '@hivespace/core'
import { ProductCard } from '@hivespace/ui'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import type { SearchItem } from './api'

const props = defineProps<{ item: SearchItem; /** The shop's own page leaves the shop out (SCR-STF-004). */ hideShop?: boolean }>()
const { t, locale } = useI18n()

const price = computed(() => {
  const { min, max } = props.item.price
  const low = formatMoney(min, locale.value)
  return min.amount === max.amount ? low : `${low} – ${formatMoney(max, locale.value)}`
})
</script>

<template>
  <ProductCard
    :title="item.title"
    :price="price"
    :shop-name="hideShop ? null : item.shop.name"
    :shop-to="`/shops/${item.shop.id}`"
    :sold-out="item.soldOut"
    :labels="{ noReviews: t('search.card.noReviews'), soldOut: t('search.card.soldOut'), shop: t('search.card.shop', { name: item.shop.name }) }"
    :to="`/products/${item.productId}`"
    :link-as="RouterLink"
    data-testid="product-card"
  />
</template>
