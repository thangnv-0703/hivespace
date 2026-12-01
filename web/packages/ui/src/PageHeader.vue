<script setup lang="ts">
import { ChevronRight } from '@lucide/vue'

/** Title row with breadcrumb on the right (design.md §4, SEL). The last crumb is the current page. */
export interface Crumb {
  label: string
  to?: string
}

defineProps<{ title: string; crumbs: Crumb[]; navLabel: string }>()
</script>


<template>
  <!-- With page actions the breadcrumb moves above the title, and the actions take the right side (design.md §3). -->
  <div :class="['mb-6 flex flex-wrap items-center justify-between gap-3', $slots.actions ? 'sm:items-end' : '']">
    <div :class="['flex flex-wrap items-center gap-3', $slots.actions ? 'order-2 w-full sm:w-auto' : '']">
      <h1 tabindex="-1" class="text-xl font-semibold text-text-primary focus:outline-none">{{ title }}</h1>
      <slot name="badge" />
    </div>
    <div v-if="$slots.actions" class="order-3 flex w-full flex-col gap-3 sm:w-auto sm:flex-row">
      <slot name="actions" />
    </div>
    <nav :aria-label="navLabel" :class="$slots.actions ? 'order-1 w-full' : ''">
      <ol class="flex items-center gap-2 text-sm text-text-muted">
        <li v-for="(crumb, index) in crumbs" :key="crumb.label" class="flex items-center gap-2">
          <a v-if="crumb.to && index < crumbs.length - 1" :href="crumb.to" class="hover:text-text-primary">{{ crumb.label }}</a>
          <span v-else class="text-text-primary" aria-current="page">{{ crumb.label }}</span>
          <ChevronRight v-if="index < crumbs.length - 1" class="size-4" aria-hidden="true" />
        </li>
      </ol>
    </nav>
  </div>
</template>
