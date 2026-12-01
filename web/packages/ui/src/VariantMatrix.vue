<script setup lang="ts">
/**
 * The variant table (design.md §4.8): one row per option combination with its price and stock, and a "Set for all" header row
 * that fills every row and leaves each editable. Cells are `control-sm` on desktop; below `md` each row is a stacked card headed
 * by its combination. A cell error outlines the cell and shows its message under the row. Strings come from the caller.
 */
import { ref, useId } from 'vue'

import Badge from './Badge.vue'
import Button from './Button.vue'
import Input from './Input.vue'
import MoneyInput from './MoneyInput.vue'

export interface VariantRow {
  /** The combination, one value per option, in option order. */
  combination: string[]
  price: number | null
  stock: string
  priceError?: string
  stockError?: string
  // The rest is read only with `stockColumns`.
  /** A combination that is not saved yet. */
  isNew?: boolean
  /** Already formatted; left out when unknown or for a new row. */
  reserved?: string
  available?: string
  soldOut?: boolean
  /** The stock input differs from what was loaded. */
  changed?: boolean
  stockDisabled?: boolean
}

export interface VariantMatrixLabels {
  setForAll: string
  apply: string
  price: string
  stock: string
  /** "{combination} price" */
  priceCell: string
  /** "{combination} stock" */
  stockCell: string
  // The rest is needed only with `stockColumns`.
  reserved?: string
  available?: string
  newBadge?: string
  soldOut?: string
  changed?: string
  /** "Reserved {reserved}, available {available}" */
  stockDescription?: string
}

const props = defineProps<{
  optionNames: string[]
  rows: VariantRow[]
  labels: VariantMatrixLabels
  locale: 'vi' | 'en'
  disabled?: boolean
  /** Adds the read-only Reserved and Available columns. */
  stockColumns?: boolean
}>()
const emit = defineEmits<{
  price: [index: number, value: number | null]
  stock: [index: number, value: string]
  /** Fill every row from the non-empty bulk fields. */
  apply: [price: number | null, stock: string]
}>()

const bulkPrice = ref<number | null>(null)
const bulkStock = ref('')
const name = (row: VariantRow) => row.combination.join(' / ')
const id = useId()
/** What a screen reader hears with the stock input: the limit the new total must respect. */
const describe = (row: VariantRow) =>
  (props.labels.stockDescription ?? '').replace('{reserved}', row.reserved ?? '—').replace('{available}', row.available ?? '—')

function apply() {
  emit('apply', bulkPrice.value, bulkStock.value.trim())
  bulkPrice.value = null
  bulkStock.value = ''
}
</script>

<template>
  <div>
    <!-- md and up: the table -->
    <div class="hidden overflow-x-auto rounded-lg border border-border-default md:block">
      <table class="w-full text-sm">
        <thead class="bg-bg-subtle text-left text-xs font-medium uppercase text-text-muted">
          <tr>
            <th v-for="option in optionNames" :key="option" scope="col" class="px-4 py-3">{{ option }}</th>
            <th scope="col" class="px-4 py-3">{{ labels.price }}</th>
            <th scope="col" class="px-4 py-3">{{ labels.stock }}</th>
            <template v-if="stockColumns">
              <th scope="col" class="px-4 py-3 text-right">{{ labels.reserved }}</th>
              <th scope="col" class="px-4 py-3 text-right">{{ labels.available }}</th>
            </template>
          </tr>
          <tr class="border-t border-border-default normal-case">
            <th scope="row" :colspan="optionNames.length" class="px-4 py-2 text-sm font-medium text-text-secondary">{{ labels.setForAll }}</th>
            <td class="px-4 py-2"><MoneyInput v-model="bulkPrice" size="sm" :locale="locale" :aria-label="`${labels.setForAll}: ${labels.price}`" :disabled="disabled" data-testid="bulk-price" /></td>
            <td class="px-4 py-2">
              <div class="flex items-center gap-2">
                <Input v-model="bulkStock" inputmode="numeric" class="lg:min-h-9" :aria-label="`${labels.setForAll}: ${labels.stock}`" :disabled="disabled" data-testid="bulk-stock" />
                <Button variant="secondary" size="sm" :disabled="disabled" data-testid="bulk-apply" @click="apply">{{ labels.apply }}</Button>
              </div>
            </td>
            <td v-if="stockColumns" colspan="2" />
          </tr>
        </thead>
        <tbody>
          <template v-for="(row, index) in rows" :key="row.combination.join('\u001f')">
            <tr class="border-t border-border-default" data-testid="variant-row">
              <td v-for="(value, i) in row.combination" :key="i" class="px-4 py-2 text-text-primary">
                {{ value }}
                <Badge v-if="row.isNew && i === row.combination.length - 1" tone="info" size="sm" class="ml-2">{{ labels.newBadge }}</Badge>
              </td>
              <td class="px-4 py-2">
                <MoneyInput
                  :model-value="row.price"
                  size="sm"
                  :locale="locale"
                  :invalid="!!row.priceError"
                  :aria-label="labels.priceCell.replace('{combination}', name(row))"
                  :disabled="disabled"
                  :data-field="`variants[${index}].price`"
                  @update:model-value="(v: number | null) => emit('price', index, v)"
                />
              </td>
              <td class="px-4 py-2">
                <div class="flex items-center gap-2">
                <span v-if="row.changed" class="size-1.5 shrink-0 rounded-full bg-action-primary-bg" data-testid="stock-changed">
                  <span class="sr-only">{{ labels.changed }}</span>
                </span>
                <input
                  :value="row.stock"
                  inputmode="numeric"
                  :aria-label="labels.stockCell.replace('{combination}', name(row))"
                  :aria-invalid="row.stockError ? true : undefined"
                  :disabled="disabled || row.stockDisabled"
                  :aria-describedby="stockColumns ? `${id}-stock-${index}` : undefined"
                  :data-field="`variants[${index}].stock`"
                  :class="[
                    'min-h-11 w-full rounded-lg border bg-bg-surface px-3.5 text-right tabular-nums text-sm text-text-primary focus-visible:shadow-focus focus-visible:outline-2 focus-visible:outline-focus-ring disabled:cursor-not-allowed disabled:opacity-50 lg:min-h-9',
                    row.stockError ? 'border-feedback-error-icon' : 'border-border-control',
                  ]"
                  @input="emit('stock', index, ($event.target as HTMLInputElement).value)"
                />
                </div>
                <span v-if="stockColumns" :id="`${id}-stock-${index}`" class="sr-only">{{ describe(row) }}</span>
              </td>
              <template v-if="stockColumns">
                <td class="px-4 py-2 text-right tabular-nums text-text-muted" data-testid="reserved">{{ row.reserved ?? '—' }}</td>
                <td :class="['px-4 py-2 text-right tabular-nums', row.soldOut ? 'text-feedback-warning-fg' : 'text-text-muted']" data-testid="available">
                  {{ row.available ?? '—' }}<span v-if="row.soldOut"> · {{ labels.soldOut }}</span>
                </td>
              </template>
            </tr>
            <tr v-if="row.priceError || row.stockError">
              <td :colspan="optionNames.length + (stockColumns ? 4 : 2)" class="px-4 pb-2 text-xs text-feedback-error-fg" data-testid="row-error">
                {{ [row.priceError, row.stockError].filter(Boolean).join(' ') }}
              </td>
            </tr>
          </template>
        </tbody>
      </table>
    </div>

    <!-- below md: stacked cards, the bulk row first -->
    <div class="space-y-3 md:hidden">
      <div class="space-y-3 rounded-lg border border-border-default p-4">
        <p class="text-sm font-medium text-text-secondary">{{ labels.setForAll }}</p>
        <MoneyInput v-model="bulkPrice" :locale="locale" :label="labels.price" :disabled="disabled" />
        <Input v-model="bulkStock" inputmode="numeric" :label="labels.stock" :disabled="disabled" />
        <Button variant="secondary" class="w-full" :disabled="disabled" @click="apply">{{ labels.apply }}</Button>
      </div>
      <div v-for="(row, index) in rows" :key="row.combination.join('\u001f')" class="space-y-3 rounded-lg border border-border-default p-4">
        <p class="text-sm font-medium text-text-primary">
          {{ name(row) }}
          <Badge v-if="row.isNew" tone="info" size="sm" class="ml-2">{{ labels.newBadge }}</Badge>
        </p>
        <MoneyInput
          :model-value="row.price"
          :locale="locale"
          :label="labels.price"
          :error="row.priceError"
          :disabled="disabled"
          @update:model-value="(v: number | null) => emit('price', index, v)"
        />
        <Input
          :model-value="row.stock"
          inputmode="numeric"
          :label="labels.stock"
          :error="row.stockError"
          :disabled="disabled || row.stockDisabled"
          @update:model-value="(v: string) => emit('stock', index, v)"
        />
        <p v-if="stockColumns" :class="['text-xs', row.soldOut ? 'text-feedback-warning-fg' : 'text-text-muted']">
          {{ describe(row) }}<span v-if="row.soldOut"> · {{ labels.soldOut }}</span>
        </p>
      </div>
    </div>
  </div>
</template>
