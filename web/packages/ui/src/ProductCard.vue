<script setup lang="ts">
/**
 * One product in a grid (design.md §4.7). A container with one or two sibling links and no other control: the title link is
 * stretched over the whole card, and the shop name (when `shopTo` is given) is a second link above it, so a link never sits
 * inside a link. Images (FEAT-036) and reviews (FEAT-033) do not exist yet, so it shows the placeholder and "no reviews".
 * Presentational: text arrives formatted and translated.
 */
import { Image, Star, Store } from '@lucide/vue'
import { computed, type Component } from 'vue'
import Badge from './Badge.vue'

const props = defineProps<{
  title: string
  /** Formatted price, or "lowest – highest". */
  price: string
  shopName?: string | null
  /** Where the shop name leads; without it the name is plain text. */
  shopTo?: string
  soldOut?: boolean
  /** `shop` is the translated accessible name of the shop link, for example "Shop Tiệm Áo". */
  labels: { noReviews: string; soldOut: string; shop?: string }
  to: string
  /** For example RouterLink, so this package stays free of vue-router. */
  linkAs?: string | Component
}>()

const target = (to: string) => (props.linkAs ? { to } : { href: to })
</script>

<template>
  <div
    class="relative flex h-full flex-col overflow-hidden rounded-xl border border-border-default bg-bg-surface transition duration-150 hover:-translate-y-px hover:shadow-md motion-reduce:hover:translate-y-0"
  >
    <span class="relative flex aspect-square items-center justify-center bg-bg-subtle">
      <Image :class="['size-8 text-text-muted', soldOut ? 'opacity-60' : '']" aria-hidden="true" />
      <Badge v-if="soldOut" size="sm" class="absolute left-2 top-2 border border-border-default !bg-bg-surface">{{ labels.soldOut }}</Badge>
    </span>
    <span class="flex flex-1 flex-col gap-1 p-3">
      <component
        :is="linkAs ?? 'a'"
        v-bind="target(to)"
        class="line-clamp-2 text-sm text-text-primary after:absolute after:inset-0 after:rounded-xl focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-focus-ring"
      >
        {{ title }}
      </component>
      <span class="text-md font-semibold tabular-nums text-commerce-price">{{ price }}</span>
      <span class="mt-auto flex items-center gap-1 text-xs text-text-muted">
        <Star class="size-3.5" aria-hidden="true" />{{ labels.noReviews }}
      </span>
      <component
        :is="linkAs ?? 'a'"
        v-if="shopName && shopTo"
        v-bind="target(shopTo)"
        :aria-label="labels.shop"
        class="relative z-[var(--z-raised)] -mb-3 flex min-h-11 w-fit max-w-full items-center gap-1 text-xs text-text-secondary hover:text-text-link-hover hover:underline focus-visible:outline-2 focus-visible:outline-focus-ring"
      >
        <Store class="size-3.5 shrink-0" aria-hidden="true" /><span class="truncate">{{ shopName }}</span>
      </component>
      <span v-else-if="shopName" class="truncate text-xs text-text-muted">{{ shopName }}</span>
    </span>
  </div>
</template>
