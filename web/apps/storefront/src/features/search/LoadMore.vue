<script setup lang="ts">
// The count and "Load more" under a grid; a failed page keeps the cards and offers the same page again.
import { Alert, Button } from '@hivespace/ui'

defineProps<{ shown: number; total: number; hasMore: boolean; status: 'idle' | 'loading' | 'error'; failedTitle: string }>()
const emit = defineEmits<{ more: [] }>()
</script>

<template>
  <div v-if="hasMore" class="mt-6 flex flex-col items-center gap-4">
    <Alert v-if="status === 'error'" variant="error" :title="failedTitle" class="w-full">
      <template #action>
        <Button variant="secondary" @click="emit('more')">{{ $t('common.retry') }}</Button>
      </template>
    </Alert>
    <template v-else>
      <p class="text-sm text-text-muted">{{ $t('search.shown', { shown, total }) }}</p>
      <Button variant="secondary" :loading="status === 'loading'" @click="emit('more')">{{ $t('search.loadMore') }}</Button>
    </template>
  </div>
</template>
