<script setup lang="ts">
// SCR-SEL-004 category picker (ui-design U-17): one column per level, loaded lazily (FEAT-014 D-4). Only a leaf can be used
// (FR-CAT-003, AC-012-1.3); names follow the UI locale (FR-LOC-007). Re-opens on the current choice with its columns restored.
import { Alert, Button, Modal, Spinner } from '@hivespace/ui'
import { ChevronRight } from '@lucide/vue'
import { computed, nextTick, onMounted, reactive, useTemplateRef } from 'vue'
import { useI18n } from 'vue-i18n'

import { loadChildren, type CategoryItem } from './api'

const props = defineProps<{ initialPath: CategoryItem[] }>()
const emit = defineEmits<{ close: [chosen?: CategoryItem[]] }>()

const { t, locale } = useI18n()

interface Column {
  parentId?: number
  items: CategoryItem[]
  loading: boolean
  failed: boolean
  chosen?: number
}

const columns = reactive<Column[]>([])
const row = useTemplateRef<HTMLElement>('row')
const name = (item: { name: { vi: string; en: string } }) =>
  locale.value === 'en' ? item.name.en : item.name.vi

const path = computed(() =>
  columns.flatMap((c) => {
    const item = c.items.find((i) => i.id === c.chosen)
    return item ? [item] : []
  }),
)
const leaf = computed(() => {
  const last = path.value[path.value.length - 1]
  return last?.isLeaf ? last : undefined
})

async function fill(column: Column) {
  column.loading = true
  column.failed = false
  const result = await loadChildren(column.parentId)
  column.loading = false
  if (result.ok) column.items = result.data
  else column.failed = true
}

async function choose(index: number, item: CategoryItem) {
  const column = columns[index]
  if (!column) return
  column.chosen = item.id
  columns.splice(index + 1)
  if (!item.isLeaf) {
    const next = reactive<Column>({ parentId: item.id, items: [], loading: true, failed: false })
    columns.push(next)
    // Past three levels the row scrolls: bring the new column into view.
    await nextTick()
    row.value?.scrollTo?.({ left: row.value.scrollWidth, behavior: 'smooth' })
    await fill(next)
  }
}

function onKeydown(event: KeyboardEvent) {
  if (event.key !== 'ArrowDown' && event.key !== 'ArrowUp') return
  const buttons = [
    ...(event.currentTarget as HTMLElement).querySelectorAll<HTMLButtonElement>(
      'button[data-item]',
    ),
  ]
  const at = buttons.indexOf(document.activeElement as HTMLButtonElement)
  const next = buttons[(at + (event.key === 'ArrowDown' ? 1 : buttons.length - 1)) % buttons.length]
  if (next) {
    event.preventDefault()
    next.focus()
  }
}

onMounted(async () => {
  const root = reactive<Column>({ items: [], loading: true, failed: false })
  columns.push(root)
  await fill(root)
  // Restore the current choice level by level.
  for (const [i, item] of props.initialPath.entries()) {
    const column = columns[i]
    if (!column?.items.some((x) => x.id === item.id)) break
    await choose(i, column.items.find((x) => x.id === item.id) as CategoryItem)
  }
})
</script>

<template>
  <Modal :title="t('products.picker.title')" size="lg" @close="emit('close')">
    <nav
      v-if="path.length > 0"
      class="mb-3 flex flex-wrap items-center gap-1 text-sm text-text-muted"
      :aria-label="t('common.breadcrumb')"
    >
      <template v-for="(item, i) in path" :key="item.id">
        <ChevronRight v-if="i > 0" class="size-4" aria-hidden="true" />
        <span :class="i === path.length - 1 ? 'text-text-primary' : ''">{{ name(item) }}</span>
      </template>
    </nav>
    <!-- Each column is a third of the row; the 12 px gutter is split as 6 px padding per side, pulled back with -mx-1.5,
         so three levels fill the dialog edge to edge and a fourth scrolls (ui-design SCR-SEL-004 picker). -->
    <div ref="row" class="-mx-1.5 flex overflow-x-auto pb-2">
      <div
        v-for="(column, index) in columns"
        :key="column.parentId ?? 'root'"
        class="w-1/3 shrink-0 px-1.5"
      >
        <div
          role="group"
          :aria-label="t('products.picker.level', { n: index + 1 })"
          class="max-h-96 overflow-y-auto rounded-lg border border-border-default p-1"
          data-testid="picker-column"
          @keydown="onKeydown"
        >
          <div v-if="column.loading" class="flex justify-center p-4">
            <Spinner size="sm" :label="t('products.picker.title')" />
          </div>
          <Alert v-else-if="column.failed" variant="error" :title="t('products.picker.loadFailed')">
            <template #action>
              <Button
                variant="secondary"
                size="sm"
                data-testid="picker-retry"
                @click="fill(column)"
                >{{ t('products.picker.retry') }}</Button
              >
            </template>
          </Alert>
          <button
            v-for="item in column.items"
            v-else
            :key="item.id"
            type="button"
            data-item
            :aria-pressed="column.chosen === item.id"
            :class="[
              'flex h-10 w-full items-center justify-between gap-2 rounded-lg px-3 text-left text-sm focus-visible:outline-2 focus-visible:outline-focus-ring',
              column.chosen === item.id
                ? 'bg-brand-50 text-brand-600 dark:bg-brand-950 dark:text-brand-300'
                : 'text-text-primary hover:bg-bg-subtle',
            ]"
            @click="choose(index, item)"
          >
            <span class="min-w-0 truncate">{{ name(item) }}</span>
            <ChevronRight v-if="!item.isLeaf" class="size-4 shrink-0" aria-hidden="true" />
          </button>
        </div>
      </div>
    </div>
    <template #footer>
      <p class="text-sm text-text-muted sm:mr-auto" data-testid="picker-selected">
        {{
          leaf
            ? t('products.picker.selected', { path: path.map(name).join(' › ') })
            : t('products.picker.chooseLeaf')
        }}
      </p>
      <Button variant="secondary" class="w-full sm:w-auto" @click="emit('close')">{{
        t('products.picker.cancel')
      }}</Button>
      <Button
        class="w-full sm:w-auto"
        :disabled="!leaf"
        data-testid="picker-use"
        @click="emit('close', path)"
        >{{ t('products.picker.use') }}</Button
      >
    </template>
  </Modal>
</template>
