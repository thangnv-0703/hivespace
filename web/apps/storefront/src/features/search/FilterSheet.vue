<script setup lang="ts">
// The phone's "Filters" panel (a bottom sheet below sm), opened through useModal. It holds the price only.
import { Button, Modal } from '@hivespace/ui'
import { useTemplateRef } from 'vue'
import PriceFilter, { type PriceBounds } from './PriceFilter.vue'

defineProps<{ minPrice?: number; maxPrice?: number }>()
const emit = defineEmits<{ close: [bounds?: PriceBounds] }>()
const filter = useTemplateRef('filter')
</script>

<template>
  <Modal :title="$t('search.filters')" @close="emit('close')">
    <h3 class="mb-2 text-md font-semibold text-text-primary">{{ $t('search.priceRange') }}</h3>
    <PriceFilter ref="filter" :min-price="minPrice" :max-price="maxPrice" hide-actions @apply="emit('close', $event)" />
    <template #footer>
      <Button variant="secondary" @click="emit('close', {})">{{ $t('search.clearFilters') }}</Button>
      <Button @click="filter?.submit()">{{ $t('search.apply') }}</Button>
    </template>
  </Modal>
</template>
