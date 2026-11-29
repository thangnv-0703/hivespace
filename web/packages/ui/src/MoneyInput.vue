<script setup lang="ts">
/**
 * A VND amount (design.md §4.2 Money input): digits only, shown with the locale's thousands separator (vi `199.000`, en `199,000`)
 * and a `₫` suffix. VND has no minor unit, so the model is whole dong, or `null` while empty. The caller sends
 * `{ amount, currency: "VND" }`.
 */
import { computed, useId } from 'vue'

defineOptions({ inheritAttrs: false })

const props = withDefaults(
  defineProps<{
    modelValue: number | null
    locale?: 'vi' | 'en'
    label?: string
    error?: string
    hint?: string
    required?: boolean
    disabled?: boolean
    /** `sm` is the 36 px control for SEL desktop tables (design.md §3). */
    size?: 'md' | 'sm'
    /** Outline as invalid without a message here, for table cells whose message shows under the row (VariantMatrix). */
    invalid?: boolean
  }>(),
  { locale: 'vi', label: undefined, error: undefined, hint: undefined, required: false, disabled: false, size: 'md', invalid: false },
)
const emit = defineEmits<{ 'update:modelValue': [value: number | null] }>()

const id = useId()
const separator = computed(() => (props.locale === 'en' ? ',' : '.'))
const shown = computed(() => (props.modelValue === null ? '' : String(props.modelValue).replace(/\B(?=(\d{3})+(?!\d))/g, separator.value)))

function onInput(event: Event) {
  const target = event.target as HTMLInputElement
  const digits = target.value.replace(/\D/g, '').replace(/^0+(?=\d)/, '').slice(0, 15)
  const value = digits === '' ? null : Number(digits)
  emit('update:modelValue', value)
  // Re-show the cleaned, separated value even when the model did not change (a typed letter).
  target.value = value === null ? '' : String(value).replace(/\B(?=(\d{3})+(?!\d))/g, separator.value)
}
</script>

<template>
  <div>
    <label v-if="label" :for="id" class="mb-1.5 block text-sm font-medium text-text-secondary">
      {{ label }}<span v-if="required" class="text-feedback-error-fg" aria-hidden="true"> *</span>
    </label>
    <div class="relative">
      <input
        :id="id"
        v-bind="$attrs"
        type="text"
        inputmode="numeric"
        autocomplete="off"
        :value="shown"
        :disabled="disabled"
        :required="required"
        :aria-invalid="error || invalid ? true : undefined"
        :aria-describedby="error ? `${id}-error` : hint ? `${id}-hint` : undefined"
        :class="[
          'w-full rounded-lg border bg-bg-surface pl-3.5 pr-9 text-right tabular-nums text-base text-text-primary sm:text-sm placeholder:text-text-muted focus-visible:shadow-focus focus-visible:outline-2 focus-visible:outline-focus-ring disabled:cursor-not-allowed disabled:opacity-50',
          size === 'sm' ? 'min-h-11 lg:min-h-9' : 'min-h-11',
          error || invalid ? 'border-feedback-error-icon' : 'border-border-control',
        ]"
        @input="onInput"
      />
      <span class="pointer-events-none absolute inset-y-0 right-3.5 flex items-center text-sm text-text-muted" aria-hidden="true">₫</span>
    </div>
    <p v-if="error" :id="`${id}-error`" role="alert" class="mt-1 text-xs text-feedback-error-fg">{{ error }}</p>
    <p v-else-if="hint" :id="`${id}-hint`" class="mt-1 text-xs text-text-muted">{{ hint }}</p>
  </div>
</template>
