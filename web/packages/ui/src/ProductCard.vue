<script setup lang="ts">
/**
 * One product in a grid (design.md §4.7). The whole card is one link. Images (FEAT-036) and reviews (FEAT-033) do not
 * exist yet, so it shows the placeholder and "no reviews". Presentational: text arrives formatted and translated.
 */
import { Image, Star } from '@lucide/vue'
import { computed, type Component } from 'vue'
import Badge from './Badge.vue'

const props = defineProps<{
  title: string
  /** Formatted price, or "lowest – highest". */
  price: string
  shopName?: string | null
  soldOut?: boolean
  labels: { noReviews: string; soldOut: string }
  to: string
  /** For example RouterLink, so this package stays free of vue-router. */
  linkAs?: string | Component
}>()

const linkAttrs = computed(() => (props.linkAs ? { to: props.to } : { href: props.to }))
</script>

<template>
  <component
    :is="linkAs ?? 'a'"
    v-bind="linkAttrs"
    class="flex h-full flex-col overflow-hidden rounded-xl border border-border-default bg-bg-surface transition duration-150 hover:-translate-y-px hover:shadow-md focus-visible:outline-2 focus-visible:outline-focus-ring motion-reduce:hover:translate-y-0"
  >
    <span class="relative flex aspect-square items-center justify-center bg-bg-subtle">
      <Image :class="['size-8 text-text-muted', soldOut ? 'opacity-60' : '']" aria-hidden="true" />
      <Badge v-if="soldOut" size="sm" class="absolute left-2 top-2 border border-border-default !bg-bg-surface">{{ labels.soldOut }}</Badge>
    </span>
    <span class="flex flex-1 flex-col gap-1 p-3">
      <span class="line-clamp-2 text-sm text-text-primary">{{ title }}</span>
      <span class="text-md font-semibold tabular-nums text-commerce-price">{{ price }}</span>
      <span class="mt-auto flex items-center gap-1 text-xs text-text-muted">
        <Star class="size-3.5" aria-hidden="true" />{{ labels.noReviews }}
      </span>
      <span v-if="shopName" class="truncate text-xs text-text-muted">{{ shopName }}</span>
    </span>
  </component>
</template>
