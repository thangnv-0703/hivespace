<script setup lang="ts">
// SCR-SEL-003 *quick stock* (FEAT-013, U-26): new on-hand totals for one product's variants, saved together or not at all.
// Only the rows the seller changed are sent. Resolves `true` after a save.
import { Alert, Button, Input, Modal, Skeleton } from '@hivespace/ui'
import { computed, onMounted, ref } from 'vue'
import { useI18n } from 'vue-i18n'

import { loadProduct, saveStock, type VariantDetail } from './api'
import { LIMITS, changeProblem } from './model'
import { useProductActions } from './useProductActions'

const props = defineProps<{ productId: string; title: string }>()
const emit = defineEmits<{ close: [saved?: boolean] }>()

const { t, locale } = useI18n()
const { leftTheSession, notify } = useProductActions()
const number = (n: number) => new Intl.NumberFormat(locale.value === 'en' ? 'en-US' : 'vi-VN').format(n)

interface Row {
  variantId: string
  name: string
  loaded: string
  value: string
  reserved: number | null
  onHand: number | null
  error?: string
}

const rows = ref<Row[]>([])
const loading = ref(true)
const loadFailed = ref(false)
const saving = ref(false)
const problem = ref<'' | 'changed' | 'failed'>('')

const unavailable = computed(() => rows.value.some((r) => r.reserved === null))
const changed = computed(() => rows.value.filter((r) => r.value.trim() !== r.loaded))

const toRow = (variant: VariantDetail): Row => {
  const loaded = variant.stock ? String(variant.stock.onHand) : ''
  return {
    variantId: variant.variantId,
    name: variant.optionValues.join(' / ') || t('products.list.defaultVariant'),
    loaded,
    value: loaded,
    reserved: variant.stock?.reserved ?? null,
    onHand: variant.stock?.onHand ?? null,
  }
}

async function load() {
  loading.value = true
  loadFailed.value = false
  problem.value = ''
  const result = await loadProduct(props.productId)
  loading.value = false
  if (result.ok) {
    rows.value = result.data.variants.map(toRow)
    return
  }
  if (await leftTheSession(changeProblem(result.failure), '/products')) return emit('close')
  loadFailed.value = true
}
onMounted(load)

/** Available as the seller types: the new total less what is reserved, never below 0. */
function available(row: Row): number | null {
  if (row.reserved === null || row.onHand === null) return null
  const typed = Number(row.value.trim())
  const onHand = row.value.trim() !== '' && Number.isInteger(typed) && typed >= 0 ? typed : row.onHand
  return Math.max(0, onHand - row.reserved)
}
const shown = (n: number | null) => (n === null ? '—' : number(n))

function setValue(row: Row, value: string) {
  row.value = value
  row.error = undefined
}

const outOfRange = (value: string) => {
  const n = Number(value.trim())
  return value.trim() === '' || !Number.isInteger(n) || n < 0 || n > LIMITS.stockMax
}

async function save() {
  const sent = changed.value
  if (sent.length === 0 || saving.value) return
  problem.value = ''
  for (const row of sent) row.error = outOfRange(row.value) ? t('products.errors.stockRange', { max: number(LIMITS.stockMax) }) : undefined
  if (sent.some((r) => r.error)) return

  saving.value = true
  const result = await saveStock(props.productId, sent.map((r) => ({ variantId: r.variantId, onHand: Number(r.value.trim()) })))
  saving.value = false
  if (result.ok) {
    notify({ variant: 'success', title: t('products.list.stock.saved') })
    return emit('close', true)
  }
  const found = changeProblem(result.failure)
  if (await leftTheSession(found, '/products')) return emit('close')
  if (found.kind === 'changed') problem.value = 'changed'
  else if (found.kind === 'reserved' || found.kind === 'invalid') {
    let placed = false
    for (const detail of found.kind === 'reserved' ? found.cells : found.details) {
      // `variants[k]` is the k-th entry of what was sent.
      const index = /^variants\[(\d+)\]/.exec(detail.field)?.[1]
      const row = index === undefined ? undefined : sent[Number(index)]
      if (row) {
        row.error = detail.message ?? t('products.errors.invalid')
        placed = true
      }
    }
    if (!placed) problem.value = 'failed'
  } else problem.value = 'failed'
}
</script>

<template>
  <Modal :title="t('products.list.stock.title')" :busy="saving" @close="emit('close')">
    <div class="space-y-4" data-testid="quick-stock">
      <p class="text-sm text-text-muted">{{ title }}</p>

      <Alert v-if="problem === 'changed'" variant="error" :title="t('products.list.stock.changed')">
        <template #action>
          <Button variant="secondary" size="sm" data-testid="stock-reload" @click="load">{{ t('products.edit.reload') }}</Button>
        </template>
      </Alert>
      <Alert v-else-if="problem === 'failed'" variant="error" :title="t('products.list.stock.failed')" data-testid="stock-failed" />

      <div v-if="loading" class="space-y-3" aria-busy="true" data-testid="stock-loading">
        <Skeleton v-for="n in 3" :key="n" class="h-11" />
      </div>
      <Alert v-else-if="loadFailed" variant="error" :title="t('products.list.stock.loadFailed')">
        <template #action>
          <Button variant="secondary" size="sm" @click="load">{{ t('products.picker.retry') }}</Button>
        </template>
      </Alert>
      <form v-else id="quick-stock-form" novalidate @submit.prevent="save">
        <Alert v-if="unavailable" variant="warning" class="mb-4" :title="t('products.list.stock.unavailable')" data-testid="stock-unavailable">
          <template #action>
            <Button variant="secondary" size="sm" @click="load">{{ t('products.picker.retry') }}</Button>
          </template>
        </Alert>
        <p class="mb-3 text-xs text-text-muted">{{ t('products.list.stock.help', { max: number(LIMITS.stockMax) }) }}</p>
        <div class="max-h-[60vh] overflow-y-auto">
          <!-- From `sm` a table; below it each row stacks into one block. -->
          <table class="block w-full text-sm sm:table">
            <thead class="sticky top-0 hidden bg-bg-subtle text-left text-xs font-medium uppercase text-text-muted sm:table-header-group">
              <tr>
                <th scope="col" class="px-3 py-2">{{ t('products.list.stock.variant') }}</th>
                <th scope="col" class="px-3 py-2 text-right">{{ t('products.list.stock.reserved') }}</th>
                <th scope="col" class="px-3 py-2 text-right">{{ t('products.list.stock.available') }}</th>
                <th scope="col" class="px-3 py-2 text-right">{{ t('products.list.stock.onHand') }}</th>
              </tr>
            </thead>
            <tbody class="block sm:table-row-group">
              <tr v-for="row in rows" :key="row.variantId" class="block border-b border-border-default py-2 sm:table-row" data-testid="stock-row">
                <th scope="row" class="block px-3 py-1 text-left font-medium text-text-primary sm:table-cell">{{ row.name }}</th>
                <td class="inline-block px-3 py-1 text-right tabular-nums text-text-muted sm:table-cell" data-testid="stock-reserved">
                  <span class="mr-1 sm:hidden">{{ t('products.list.stock.reserved') }}</span>{{ shown(row.reserved) }}
                </td>
                <td
                  :class="['inline-block px-3 py-1 text-right tabular-nums sm:table-cell', available(row) === 0 ? 'text-feedback-warning-fg' : 'text-text-muted']"
                  data-testid="stock-available"
                >
                  <span class="mr-1 sm:hidden">{{ t('products.list.stock.available') }}</span>{{ shown(available(row)) }}
                </td>
                <td class="block px-3 py-1 sm:table-cell sm:w-40">
                  <Input
                    :model-value="row.value"
                    inputmode="numeric"
                    class="text-right tabular-nums lg:min-h-9"
                    :aria-label="t('products.list.stock.onHandOf', { combination: row.name })"
                    :error="row.error"
                    :disabled="saving || unavailable"
                    data-testid="stock-input"
                    @update:model-value="(v: string) => setValue(row, v)"
                  />
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </form>
    </div>
    <template #footer>
      <Button variant="secondary" class="w-full sm:w-auto" :disabled="saving" data-testid="stock-cancel" @click="emit('close')">{{ t('products.footer.cancel') }}</Button>
      <Button class="w-full sm:w-auto" :loading="saving" :disabled="changed.length === 0 || unavailable" data-testid="stock-save" @click="save">{{
        t('products.list.stock.save')
      }}</Button>
    </template>
  </Modal>
</template>
