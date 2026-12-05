<script setup lang="ts">
// Product option chips (design.md §4.7): one fieldset per option, chips are toggle buttons, nothing is preselected and
// pressing a chosen chip clears it. A sold-out value stays selectable. Text comes from the caller.
import { Check } from '@lucide/vue'

const props = defineProps<{
  options: { name: string; values: string[] }[]
  /** One entry per option; `null` while unchosen. */
  modelValue: (string | null)[]
  /** Per option, the values to mark as sold out. */
  soldOut?: ReadonlySet<string>[]
  soldOutLabel: string
}>()
const emit = defineEmits<{ 'update:modelValue': [(string | null)[]] }>()

const isSoldOut = (option: number, value: string) => props.soldOut?.[option]?.has(value) ?? false

function press(option: number, value: string) {
  const next = [...props.modelValue]
  next[option] = next[option] === value ? null : value
  emit('update:modelValue', next)
}

function chip(selected: boolean, soldOut: boolean) {
  if (selected) {
    return ['border-action-primary-bg bg-brand-50 text-text-link dark:bg-brand-950', soldOut ? 'border-dashed' : '']
  }
  return [
    'border-border-control bg-bg-surface hover:bg-bg-subtle',
    soldOut ? 'border-dashed text-text-muted line-through' : 'text-text-primary',
  ]
}
</script>

<template>
  <div class="space-y-4">
    <fieldset v-for="(option, index) in options" :key="option.name" class="min-w-0">
      <legend class="mb-2 text-sm font-medium text-text-secondary">
        {{ option.name }}<template v-if="modelValue[index]">: <span class="text-text-primary">{{ modelValue[index] }}</span></template>
      </legend>
      <div class="flex flex-wrap gap-2">
        <button
          v-for="value in option.values"
          :key="value"
          type="button"
          :aria-pressed="modelValue[index] === value"
          :title="isSoldOut(index, value) ? soldOutLabel : undefined"
          :class="[
            'inline-flex min-h-11 max-w-full items-center gap-1 break-words rounded-lg border px-4 text-sm focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus-ring',
            chip(modelValue[index] === value, isSoldOut(index, value)),
          ]"
          @click="press(index, value)"
        >
          <Check v-if="modelValue[index] === value" class="size-4 shrink-0" aria-hidden="true" />
          {{ value }}<span v-if="isSoldOut(index, value)" class="sr-only">, {{ soldOutLabel.toLowerCase() }}</span>
        </button>
      </div>
    </fieldset>
  </div>
</template>
