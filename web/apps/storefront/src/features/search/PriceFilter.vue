<script setup lang="ts">
// The two price bounds. A minimum above the maximum is refused here, before any request (AC-018-4.6, BR-018-9).
import { Button, MoneyInput } from '@hivespace/ui'
import { CircleAlert } from '@lucide/vue'
import { computed, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { priceRangeInvalid } from './searchQuery'

export interface PriceBounds {
  minPrice?: number
  maxPrice?: number
}

const props = defineProps<{
  minPrice?: number
  maxPrice?: number
  /** The server refused the range (only if the check here was bypassed). */
  rejected?: boolean
  /** The caller shows its own buttons and calls `submit()` (the phone's filter sheet). */
  hideActions?: boolean
}>()
const emit = defineEmits<{ apply: [bounds: PriceBounds] }>()
const { locale } = useI18n()

const min = ref<number | null>(props.minPrice ?? null)
const max = ref<number | null>(props.maxPrice ?? null)
const refused = ref(false)
const invalid = computed(() => refused.value || props.rejected === true)
const inputLocale = computed(() => (locale.value === 'en' ? 'en' : 'vi'))

watch(
  () => [props.minPrice, props.maxPrice],
  () => {
    min.value = props.minPrice ?? null
    max.value = props.maxPrice ?? null
    refused.value = false
  },
)

function submit() {
  const bounds = { minPrice: min.value ?? undefined, maxPrice: max.value ?? undefined }
  refused.value = priceRangeInvalid(bounds.minPrice, bounds.maxPrice)
  if (!refused.value) emit('apply', bounds)
}

defineExpose({ submit })
</script>

<template>
  <form novalidate @submit.prevent="submit">
    <div class="flex items-center gap-2">
      <div class="min-w-0 flex-1">
        <MoneyInput
          v-model="min"
          :locale="inputLocale"
          :invalid="invalid"
          :aria-label="$t('search.priceFrom')"
          :placeholder="$t('search.priceFrom')"
          name="minPrice"
          class="pl-2! pr-6!"
        />
      </div>
      <span class="text-text-muted" aria-hidden="true">–</span>
      <div class="min-w-0 flex-1">
        <MoneyInput
          v-model="max"
          :locale="inputLocale"
          :invalid="invalid"
          :aria-label="$t('search.priceTo')"
          :placeholder="$t('search.priceTo')"
          name="maxPrice"
          class="pl-2! pr-6!"
        />
      </div>
    </div>
    <p v-if="invalid" role="alert" class="mt-1 flex items-start gap-1 text-xs text-feedback-error-fg">
      <CircleAlert class="size-4 shrink-0" aria-hidden="true" />{{ $t('search.priceInvalid') }}
    </p>
    <div v-if="!hideActions" class="mt-3 flex gap-2">
      <Button type="submit" variant="secondary" class="flex-1">{{ $t('search.apply') }}</Button>
      <Button v-if="props.minPrice !== undefined || props.maxPrice !== undefined" variant="ghost" @click="emit('apply', {})">
        {{ $t('search.clear') }}
      </Button>
    </div>
  </form>
</template>
