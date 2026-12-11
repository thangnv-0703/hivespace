<script setup lang="ts">
// Card-shaped placeholders, put straight into a product grid.
import { Skeleton } from '@hivespace/ui'
</script>

<template>
  <div v-for="n in 12" :key="n" data-testid="skeleton-card">
    <Skeleton class="aspect-square w-full" />
    <Skeleton class="mt-2 h-4 w-full" />
    <Skeleton class="mt-2 h-4 w-2/3" />
  </div>
</template>
