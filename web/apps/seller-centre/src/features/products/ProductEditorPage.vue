<script setup lang="ts">
// The route page of SCR-SEL-004. One component serves /products/new and /products/:productId, so the key gives each product
// its own editor instead of reusing the form of the previous one.
import { computed } from 'vue'
import { useRoute } from 'vue-router'

import ProductEditor from './ProductEditor.vue'

const route = useRoute()
const productId = computed(() => (typeof route.params.productId === 'string' && route.params.productId ? route.params.productId : undefined))
</script>

<template>
  <ProductEditor :key="productId ?? 'new'" :product-id="productId" />
</template>
