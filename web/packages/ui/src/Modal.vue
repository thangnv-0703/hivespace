<script setup lang="ts">
/**
 * The modal frame on the native `<dialog>` (ADR-0022, design.md §4.3): the browser traps focus and makes the page inert. Esc
 * and the scrim close it except while `busy`; focus returns to where it was. Below `sm` it is a bottom sheet. Open it only
 * through `useModal()`: the content component wraps this frame and emits `close`.
 */
import { onBeforeUnmount, onMounted, useId, useTemplateRef } from 'vue'

const props = withDefaults(
  defineProps<{
    title: string
    /** 400 px for confirm dialogs, 560 px for forms, 720 px for large modals. */
    size?: 'sm' | 'md' | 'lg'
    /** A submit is running: Esc and the scrim do not close it. */
    busy?: boolean
  }>(),
  { size: 'md', busy: false },
)
const emit = defineEmits<{ close: [] }>()

const titleId = useId()
const dialog = useTemplateRef<HTMLDialogElement>('dialog')
let returnFocus: HTMLElement | null = null
const widths = { sm: 'sm:max-w-[400px]', md: 'sm:max-w-[560px]', lg: 'sm:max-w-[720px]' }

onMounted(() => {
  returnFocus = document.activeElement as HTMLElement | null
  // jsdom has no showModal (ADR-0022): tests render the dialog open instead.
  if (typeof dialog.value?.showModal === 'function') dialog.value.showModal()
  else dialog.value?.setAttribute('open', '')
})

onBeforeUnmount(() => {
  if (dialog.value?.open && typeof dialog.value.close === 'function') dialog.value.close()
  returnFocus?.focus?.()
})

function onCancel(event: Event) {
  event.preventDefault()
  if (!props.busy) emit('close')
}

/** A click on the dialog box itself, outside the panel, is a click on the scrim. */
function onClick(event: MouseEvent) {
  if (event.target === dialog.value && !props.busy) emit('close')
}
</script>

<template>
  <dialog
    ref="dialog"
    :aria-labelledby="titleId"
    :class="[
      'm-0 mt-auto w-full max-w-none rounded-t-2xl bg-transparent p-0 backdrop:bg-bg-overlay sm:m-auto sm:rounded-xl',
      widths[props.size],
    ]"
    @cancel="onCancel"
    @click="onClick"
  >
    <div class="flex max-h-[90vh] flex-col rounded-t-2xl bg-bg-surface shadow-lg sm:rounded-xl">
      <header class="border-b border-border-default px-6 py-4">
        <h2 :id="titleId" class="text-lg font-semibold text-text-primary">{{ title }}</h2>
      </header>
      <div class="min-h-0 flex-1 overflow-y-auto px-6 py-4 text-sm text-text-secondary"><slot /></div>
      <footer v-if="$slots.footer" class="flex flex-col-reverse gap-3 border-t border-border-default px-6 py-4 sm:flex-row sm:items-center sm:justify-end">
        <slot name="footer" />
      </footer>
    </div>
  </dialog>
</template>
