<script setup lang="ts">
// The header's keyword box (design.md §4.7 SearchBar, keyword subset). Blank input does nothing (AC-018-2.7).
import { Button, Input } from '@hivespace/ui'
import { ArrowRight, Search } from '@lucide/vue'
import { onMounted, ref, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { keywordLocation, MAX_QUERY_LENGTH, parseSearch } from './searchQuery'

const props = defineProps<{ autofocus?: boolean }>()
const emit = defineEmits<{ submitted: [] }>()

const route = useRoute()
const router = useRouter()
const input = useTemplateRef('input')
const text = ref('')

// The field shows the keyword on the results page and is empty elsewhere.
watch(
  () => (route.name === 'search' ? (parseSearch(route.query).q ?? '') : ''),
  (q) => (text.value = q),
  { immediate: true },
)

function submit() {
  const location = keywordLocation(text.value)
  if (!location) {
    input.value?.focus()
    return
  }
  void router.push(location)
  emit('submitted')
}

onMounted(() => {
  if (props.autofocus) input.value?.focus()
})
</script>

<template>
  <form role="search" @submit.prevent="submit">
    <Input
      ref="input"
      v-model="text"
      type="search"
      :maxlength="MAX_QUERY_LENGTH"
      :placeholder="$t('common.searchPlaceholder')"
      :aria-label="$t('common.searchPlaceholder')"
    >
      <template #prepend><Search class="size-5" aria-hidden="true" /></template>
      <template #append>
        <Button type="submit" variant="ghost" icon-only :aria-label="$t('search.submit')">
          <ArrowRight class="size-5" aria-hidden="true" />
        </Button>
      </template>
    </Input>
  </form>
</template>
