<script setup lang="ts">
/** A category with its image, or a placeholder when it has none or the image fails to load (design.md §4.7). */
import { Image } from '@lucide/vue'
import { computed, ref, watch, type Component } from 'vue'

const props = defineProps<{ name: string; imageUrl: string | null; to: string; linkAs?: string | Component }>()

const failed = ref(false)
watch(
  () => props.imageUrl,
  () => (failed.value = false),
)
const linkAttrs = computed(() => (props.linkAs ? { to: props.to } : { href: props.to }))
</script>

<template>
  <component
    :is="linkAs ?? 'a'"
    v-bind="linkAttrs"
    class="flex h-full flex-col items-center gap-2 rounded-xl border border-border-default bg-bg-surface p-3 hover:shadow-md focus-visible:outline-2 focus-visible:outline-focus-ring"
  >
    <img v-if="imageUrl && !failed" :src="imageUrl" alt="" loading="lazy" class="size-16 rounded-md object-contain md:size-20" @error="failed = true" />
    <span v-else class="flex size-16 items-center justify-center rounded-md bg-bg-subtle md:size-20" data-testid="category-placeholder">
      <Image class="size-6 text-text-muted" aria-hidden="true" />
    </span>
    <span class="line-clamp-2 text-center text-sm text-text-primary">{{ name }}</span>
  </component>
</template>
