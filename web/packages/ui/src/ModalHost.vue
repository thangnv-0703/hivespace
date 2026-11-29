<script setup lang="ts">
/** Renders the modals opened through `useModal()`. Place it once in each app shell (ADR-0022). */
import { closeModal, openModals } from './useModal'
</script>

<template>
  <component :is="modal.component" v-for="modal in openModals" :key="modal.id" v-bind="modal.props" @close="(result: unknown) => closeModal(modal.id, result)" />
</template>
