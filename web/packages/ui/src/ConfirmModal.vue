<script setup lang="ts">
/**
 * A 400 px confirm dialog (design.md §4.3): a title, a body that names the object, a secondary "keep" and a confirm button.
 * Open it with `useModal().openModal(ConfirmModal, props)`; it resolves `true` on confirm and `false` otherwise.
 */
import Button from './Button.vue'
import Modal from './Modal.vue'

withDefaults(
  defineProps<{
    title: string
    body: string
    confirmLabel: string
    cancelLabel: string
    tone?: 'danger' | 'primary'
  }>(),
  { tone: 'danger' },
)
const emit = defineEmits<{ close: [confirmed: boolean] }>()
</script>

<template>
  <Modal :title="title" size="sm" @close="emit('close', false)">
    <p>{{ body }}</p>
    <template #footer>
      <Button variant="secondary" class="w-full sm:w-auto" data-testid="confirm-cancel" @click="emit('close', false)">{{ cancelLabel }}</Button>
      <Button :variant="tone" class="w-full sm:w-auto" data-testid="confirm-ok" @click="emit('close', true)">{{ confirmLabel }}</Button>
    </template>
  </Modal>
</template>
