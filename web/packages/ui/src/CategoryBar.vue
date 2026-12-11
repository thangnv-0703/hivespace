<script setup lang="ts">
/**
 * One line of category links under the storefront header (design.md §4.7). Items that do not fit are hidden, so they are
 * out of the tab order and the accessibility tree; there is never a scrollbar or a second line.
 */
import { nextTick, onBeforeUnmount, onMounted, useTemplateRef, watch, type Component } from 'vue'

const props = defineProps<{ items: { id: number; label: string; to: string }[]; navLabel: string; linkAs?: string | Component }>()

const row = useTemplateRef<HTMLElement>('row')
const linkAttrs = (to: string) => (props.linkAs ? { to } : { href: to })
let observer: ResizeObserver | undefined

function fit() {
  const element = row.value
  if (!element) return
  const items = Array.from(element.children) as HTMLElement[]
  // Show all, measure, then hide from the first that would cross the right edge.
  for (const item of items) item.hidden = false
  const edge = element.getBoundingClientRect().right
  let full = false
  for (const item of items) {
    full ||= item.getBoundingClientRect().right > edge + 0.5
    item.hidden = full
  }
}

onMounted(() => {
  if (typeof ResizeObserver === 'function' && row.value) {
    observer = new ResizeObserver(fit)
    observer.observe(row.value)
  }
  fit()
})
onBeforeUnmount(() => observer?.disconnect())
watch(
  () => props.items.map((item) => item.label).join('|'),
  async () => {
    await nextTick()
    fit()
  },
)
</script>

<template>
  <nav :aria-label="navLabel">
    <div ref="row" class="flex h-11 flex-nowrap overflow-hidden">
      <component
        :is="linkAs ?? 'a'"
        v-for="item in items"
        :key="item.id"
        v-bind="linkAttrs(item.to)"
        class="inline-flex h-11 shrink-0 items-center whitespace-nowrap rounded px-3 text-sm text-text-secondary hover:text-text-primary focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-focus-ring [&[hidden]]:hidden"
      >
        {{ item.label }}
      </component>
    </div>
  </nav>
</template>
