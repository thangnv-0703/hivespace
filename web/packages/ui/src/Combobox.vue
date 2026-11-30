<script setup lang="ts">
/**
 * A searchable select, single or multiple (design.md §4.2 Combobox). Typing filters the options ignoring case and accents. With
 * `allowsCustom`, a last item 'Use "{text}"' adds the typed text when it matches no option. Multiple values show as chips;
 * Backspace in the empty input removes the last one. A single value has a clear button; re-choosing it or Backspace clears it too. WAI-ARIA combobox pattern. Strings come from the caller (no i18n here).
 */
import { Check, ChevronDown, Plus, X } from '@lucide/vue'
import { computed, nextTick, ref, useId } from 'vue'

export interface ComboboxOption {
  value: number
  label: string
}

/** A chosen entry: an option's value, or the user's own text. */
export type ComboboxEntry = { value: number; text?: undefined } | { value?: undefined; text: string }

const props = withDefaults(
  defineProps<{
    modelValue: ComboboxEntry[]
    options: ComboboxOption[]
    multiple?: boolean
    /** The most entries a multiple combobox takes. */
    max?: number
    allowsCustom?: boolean
    label?: string
    hint?: string
    error?: string
    required?: boolean
    disabled?: boolean
    /** Shown while nothing is chosen, so the control reads as searchable ("Search or choose…"). */
    searchPlaceholder?: string
    noMatchesText: string
    /** 'Use "{text}"'. */
    useTextLabel: string
    /** 'Remove {value}'. */
    removeLabel: string
    /** 'Clear {value}': the clear button of a single combobox. */
    clearLabel?: string
  }>(),
  {
    multiple: false,
    max: 1,
    allowsCustom: false,
    label: undefined,
    hint: undefined,
    error: undefined,
    required: false,
    disabled: false,
    searchPlaceholder: undefined,
    clearLabel: 'Clear {value}',
  },
)
const emit = defineEmits<{ 'update:modelValue': [value: ComboboxEntry[]]; blur: [] }>()

const id = useId()
const listId = `${id}-list`
const query = ref('')
const open = ref(false)
const active = ref(0)
const input = ref<HTMLInputElement | null>(null)

const fold = (text: string) => text.normalize('NFD').replace(/\p{M}/gu, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase()
const clean = (text: string) => text.normalize('NFC').replace(/\s+/g, ' ').trim()

const labelOf = (entry: ComboboxEntry) => (entry.text ?? props.options.find((o) => o.value === entry.value)?.label ?? '')
const chosenValues = computed(() => new Set(props.modelValue.filter((e) => e.value !== undefined).map((e) => e.value)))
const atLimit = computed(() => props.multiple && props.modelValue.length >= props.max)
const filtered = computed(() => {
  const q = fold(clean(query.value))
  return q ? props.options.filter((o) => fold(o.label).includes(q)) : props.options
})
const ownText = computed(() => {
  const text = clean(query.value)
  if (!props.allowsCustom || !text) return null
  const taken = props.options.some((o) => o.label.toLowerCase() === text.toLowerCase())
    || props.modelValue.some((e) => labelOf(e).toLowerCase() === text.toLowerCase())
  return taken ? null : text
})
/** The rows of the list: options, then the own-text item. */
const items = computed(() => [
  ...filtered.value.map((o) => ({ key: `o${o.value}`, option: o as ComboboxOption | null, disabled: atLimit.value && !chosenValues.value.has(o.value) })),
  ...(ownText.value ? [{ key: 'own', option: null, disabled: atLimit.value }] : []),
])
const chosenSingle = computed(() => (!props.multiple && props.modelValue[0] ? props.modelValue[0] : undefined))
const shownText = computed(() => (chosenSingle.value && !open.value ? labelOf(chosenSingle.value) : query.value))
/** While a single combobox is open its value stays visible as the placeholder; typing replaces it as a search. */
const shownPlaceholder = computed(() => (chosenSingle.value ? labelOf(chosenSingle.value) : props.modelValue.length === 0 ? props.searchPlaceholder : undefined))
const canClear = computed(() => !!chosenSingle.value && !props.disabled)

/** Set while `clear()` puts the focus back, so that focus does not open the list. */
let keepClosed = false

function show() {
  if (props.disabled || keepClosed) return
  open.value = true
  active.value = Math.min(active.value, Math.max(items.value.length - 1, 0))
}

function choose(index: number) {
  const item = items.value[index]
  if (!item || item.disabled) return
  const entry: ComboboxEntry = item.option ? { value: item.option.value } : { text: ownText.value as string }
  if (!props.multiple) {
    // Choosing the checked option again clears it, as in multiple mode.
    const same = item.option && chosenValues.value.has(item.option.value)
    emit('update:modelValue', same ? [] : [entry])
    open.value = false
  } else if (item.option && chosenValues.value.has(item.option.value)) {
    emit('update:modelValue', props.modelValue.filter((e) => e.value !== item.option!.value))
  } else {
    emit('update:modelValue', [...props.modelValue, entry])
  }
  query.value = ''
  // Multiple stays open for the next pick; mousedown.prevent kept the focus in the input either way.
  if (props.multiple) void nextTick(() => input.value?.focus())
}

function clear() {
  emit('update:modelValue', [])
  query.value = ''
  open.value = false
  keepClosed = true
  input.value?.focus()
  keepClosed = false
}

function remove(index: number) {
  emit('update:modelValue', props.modelValue.filter((_, i) => i !== index))
  input.value?.focus()
}

function onKeydown(event: KeyboardEvent) {
  if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
    event.preventDefault()
    if (!open.value) return show()
    const n = items.value.length
    if (n > 0) active.value = (active.value + (event.key === 'ArrowDown' ? 1 : n - 1)) % n
  } else if (event.key === 'Enter') {
    if (open.value && items.value.length > 0) {
      event.preventDefault()
      choose(active.value)
    }
  } else if (event.key === 'Escape') {
    open.value = false
  } else if (event.key === 'Backspace' && query.value === '' && props.modelValue.length > 0) {
    if (props.multiple) remove(props.modelValue.length - 1)
    else emit('update:modelValue', [])
  }
}

function onInput(event: Event) {
  query.value = (event.target as HTMLInputElement).value
  if (!props.multiple && props.modelValue.length > 0 && query.value === '') emit('update:modelValue', [])
  active.value = 0
  show()
}

function onFocusOut(event: FocusEvent) {
  if (!(event.currentTarget as HTMLElement).contains(event.relatedTarget as Node | null)) {
    open.value = false
    query.value = ''
    emit('blur')
  }
}
</script>

<template>
  <div class="relative" @focusout="onFocusOut">
    <label v-if="label" :for="id" class="mb-1.5 block text-sm font-medium text-text-secondary">
      {{ label }}<span v-if="required" class="text-feedback-error-fg" aria-hidden="true"> *</span>
    </label>
    <div
      :class="[
        'relative flex min-h-11 w-full flex-wrap items-center gap-1.5 rounded-lg border bg-bg-surface py-1.5 pl-3.5 shadow-xs focus-within:shadow-focus',
        canClear ? 'pr-16' : 'pr-10',
        error ? 'border-feedback-error-icon' : 'border-border-control',
        disabled ? 'cursor-not-allowed opacity-50' : '',
      ]"
      @click="input?.focus()"
    >
      <template v-if="multiple">
        <span v-for="(entry, index) in modelValue" :key="`${entry.value ?? entry.text}`" class="inline-flex h-6 items-center gap-1 rounded-sm bg-bg-subtle pl-2 text-xs text-text-primary" data-testid="combobox-chip">
          {{ labelOf(entry) }}
          <button type="button" class="inline-flex size-6 items-center justify-center rounded-sm text-text-muted hover:text-text-primary focus-visible:outline-2 focus-visible:outline-focus-ring" :aria-label="removeLabel.replace('{value}', labelOf(entry))" :disabled="disabled" @click.stop="remove(index)">
            <X class="size-3.5" aria-hidden="true" />
          </button>
        </span>
      </template>
      <input
        :id="id"
        ref="input"
        role="combobox"
        type="text"
        autocomplete="off"
        aria-autocomplete="list"
        :aria-expanded="open"
        :aria-controls="listId"
        :aria-activedescendant="open && items[active] ? `${id}-${items[active]?.key}` : undefined"
        :aria-invalid="error ? true : undefined"
        :aria-describedby="error ? `${id}-error` : hint ? `${id}-hint` : undefined"
        :value="shownText"
        :placeholder="shownPlaceholder"
        :disabled="disabled"
        class="min-w-24 flex-1 bg-transparent text-base text-text-primary outline-none placeholder:text-text-muted sm:text-sm"
        @focus="show"
        @input="onInput"
        @keydown="onKeydown"
      />
      <button
        v-if="canClear"
        type="button"
        class="absolute right-9 top-2 inline-flex size-7 items-center justify-center rounded-lg text-text-muted hover:bg-bg-subtle hover:text-text-primary focus-visible:outline-2 focus-visible:outline-focus-ring"
        :aria-label="clearLabel.replace('{value}', chosenSingle ? labelOf(chosenSingle) : '')"
        data-testid="combobox-clear"
        @mousedown.prevent
        @click.stop="clear"
      >
        <X class="size-4" aria-hidden="true" />
      </button>
      <ChevronDown class="pointer-events-none absolute right-3.5 top-3 size-5 text-text-muted" aria-hidden="true" />
    </div>

    <ul
      v-show="open"
      :id="listId"
      role="listbox"
      :aria-multiselectable="multiple || undefined"
      class="absolute z-20 mt-1 max-h-80 w-full overflow-y-auto rounded-xl border border-border-default bg-bg-surface p-1 shadow-lg"
    >
      <li v-if="items.length === 0" class="flex h-10 items-center px-3 text-sm text-text-muted">{{ noMatchesText }}</li>
      <template v-for="(item, index) in items" :key="item.key">
        <li v-if="!item.option" role="separator" class="my-1 border-t border-border-default" />
        <li
          :id="`${id}-${item.key}`"
          role="option"
          :aria-selected="item.option ? chosenValues.has(item.option.value) : false"
          :aria-disabled="item.disabled || undefined"
          :class="[
            'flex h-10 cursor-pointer items-center gap-2 rounded-lg px-3 text-sm',
            index === active ? 'bg-bg-subtle' : '',
            item.disabled ? 'cursor-not-allowed opacity-50' : '',
            item.option ? 'text-text-primary' : 'text-text-link',
          ]"
          @mousedown.prevent="choose(index)"
          @mousemove="active = index"
        >
          <template v-if="item.option">
            <span class="min-w-0 flex-1 truncate">{{ item.option.label }}</span>
            <Check v-if="chosenValues.has(item.option.value)" class="size-4 shrink-0 text-text-link" aria-hidden="true" />
          </template>
          <template v-else>
            <Plus class="size-4 shrink-0" aria-hidden="true" />
            <span class="min-w-0 flex-1 truncate">{{ useTextLabel.replace('{text}', ownText ?? '') }}</span>
          </template>
        </li>
      </template>
    </ul>

    <p v-if="error" :id="`${id}-error`" role="alert" class="mt-1 text-xs text-feedback-error-fg">{{ error }}</p>
    <p v-else-if="hint" :id="`${id}-hint`" class="mt-1 text-xs text-text-muted">{{ hint }}</p>
  </div>
</template>
