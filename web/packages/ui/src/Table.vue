<script setup lang="ts" generic="Row">
/**
 * The seller centre table (design.md §4.5): a subtle header, 56 px rows with a hover fill, and below `md` one stacked card
 * per row. The caller names the columns and fills each cell through the `cell-<key>` slot; `card` draws the stacked row.
 * Strings come from the caller.
 */
export interface TableColumn {
  key: string
  label: string
  align?: 'left' | 'right'
  /** Extra classes for the column, for example a width. */
  class?: string
  /** The header text is read out but not shown (an actions column). */
  hideLabel?: boolean
}

defineProps<{
  columns: TableColumn[]
  rows: Row[]
  rowKey: (row: Row) => string
  /** Accessible name of the table; not shown. */
  caption: string
  /** Rows are being replaced: they stay, dimmed. */
  busy?: boolean
}>()

defineSlots<Record<string, (props: { row: Row }) => unknown>>()
</script>

<template>
  <div :class="busy ? 'opacity-60' : undefined" :aria-busy="busy || undefined">
    <!-- md and up. Only the narrow range scrolls sideways, so a row menu is not clipped on desktop. -->
    <div class="relative hidden overflow-x-auto md:block lg:overflow-visible">
      <table class="w-full text-sm">
        <caption class="sr-only">{{ caption }}</caption>
        <thead class="bg-bg-subtle text-xs font-medium uppercase text-text-muted">
          <tr>
            <th v-for="column in columns" :key="column.key" scope="col" :class="['px-4 py-3', column.align === 'right' ? 'text-right' : 'text-left', column.class]">
              <span :class="column.hideLabel ? 'sr-only' : undefined">{{ column.label }}</span>
            </th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="row in rows" :key="rowKey(row)" class="border-b border-border-default last:border-b-0 hover:bg-bg-subtle" data-testid="table-row">
            <td v-for="column in columns" :key="column.key" :class="['h-14 px-4 py-2', column.align === 'right' ? 'text-right' : 'text-left']">
              <slot :name="`cell-${column.key}`" :row="row" />
            </td>
          </tr>
        </tbody>
      </table>
    </div>
    <ul class="md:hidden" :aria-label="caption">
      <li v-for="row in rows" :key="rowKey(row)" class="border-b border-border-default p-4 last:border-b-0" data-testid="table-card">
        <slot name="card" :row="row" />
      </li>
    </ul>
  </div>
</template>
