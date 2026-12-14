<script setup lang="ts">
// Puts the search feature's product list into the shop page (features do not import each other) and passes its count up.
import { ShopProducts } from '@/features/search'
import { ShopPage } from '@/features/shop'
import { computed, ref } from 'vue'
import { useRoute } from 'vue-router'

const route = useRoute()
const shopId = computed(() => String(route.params.shopId))
const count = ref<number | null>()
</script>

<template>
  <ShopPage :shop-id="shopId" :product-count="count">
    <template #products><ShopProducts :shop-id="shopId" @total="count = $event" /></template>
  </ShopPage>
</template>
