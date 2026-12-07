<script setup lang="ts">
/** Breadcrumb trail (design.md §4.5): every level but the last is a link; long trails wrap and never scroll. */
import { ChevronRight } from '@lucide/vue'
import type { Component } from 'vue'
import type { Crumb } from './PageHeader.vue'

const props = defineProps<{ crumbs: Crumb[]; navLabel: string; linkAs?: string | Component }>()

const linkAttrs = (to: string) => (props.linkAs ? { to } : { href: to })
</script>

<template>
  <nav :aria-label="navLabel">
    <ol class="flex flex-wrap items-center gap-2 text-sm text-text-muted">
      <li v-for="(crumb, index) in crumbs" :key="index" class="flex min-w-0 items-center gap-2">
        <component :is="linkAs ?? 'a'" v-if="crumb.to && index < crumbs.length - 1" v-bind="linkAttrs(crumb.to)" class="hover:text-text-primary">
          {{ crumb.label }}
        </component>
        <span v-else class="break-words text-text-primary" aria-current="page">{{ crumb.label }}</span>
        <ChevronRight v-if="index < crumbs.length - 1" class="size-4 shrink-0" aria-hidden="true" />
      </li>
    </ol>
  </nav>
</template>
