<script setup lang="ts">
// SCR-STF-003 (FEAT-015 ui-design). Details and live availability are two requests, so the page shows even when stock
// cannot be checked (technical-design D-1). The description is text, never HTML.
import { formatMoney } from '@hivespace/core'
import { Alert, Avatar, Badge, Button, Card, ErrorPage, Skeleton, VariantSelector } from '@hivespace/ui'
import { ChevronRight, Image as ImageIcon, RefreshCw, RotateCcw, Star } from '@lucide/vue'
import { computed, nextTick, onUnmounted, ref, watch, watchEffect } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink, useRoute } from 'vue-router'

import { fetchAvailability, fetchProduct, type PublicProduct, type VariantAvailability } from './api'
import { allSoldOut, chosenVariant, emptyChoice, soldOutValues, type Choice } from './variantSelection'

const { t, locale } = useI18n()
const route = useRoute()

const state = ref<'loading' | 'ready' | 'notFound' | 'error'>('loading')
const product = ref<PublicProduct>()
const errorCode = ref('')
const availability = ref<'loading' | 'ready' | 'failed'>('loading')
const items = ref<VariantAvailability[]>([])
const retrying = ref(false)
const choice = ref<Choice>([])
const priceBlock = ref<HTMLElement>()
// Answers for a product the visitor has already left are dropped.
let request = 0

async function loadDetails(id: string, current: number) {
  try {
    const found = await fetchProduct(id)
    if (current !== request) return
    if (!found) {
      state.value = 'notFound'
      return
    }
    product.value = found
    choice.value = emptyChoice(found.options.length)
    // A 404 from availability wins over details that arrive after it.
    if (state.value === 'loading') state.value = 'ready'
  } catch (error) {
    if (current !== request || state.value === 'notFound') return
    errorCode.value = error instanceof Error && error.message.startsWith('common.') ? error.message : ''
    state.value = 'error'
  }
}

async function loadAvailability(id: string, current: number) {
  try {
    const found = await fetchAvailability(id)
    if (current !== request) return
    if (!found) {
      state.value = 'notFound'
      return
    }
    items.value = found
    availability.value = 'ready'
  } catch {
    if (current === request) availability.value = 'failed'
  }
}

function load() {
  const id = String(route.params.productId)
  const current = ++request
  state.value = 'loading'
  availability.value = 'loading'
  product.value = undefined
  items.value = []
  choice.value = []
  retrying.value = false
  void loadDetails(id, current)
  void loadAvailability(id, current)
}

async function retryAvailability() {
  retrying.value = true
  const current = request
  await loadAvailability(String(route.params.productId), current)
  if (current !== request) return
  retrying.value = false
  // The Alert, with the focused button, is gone: keep the focus in the summary.
  if (!showFailure.value) {
    await nextTick()
    priceBlock.value?.focus()
  }
}

watch(() => route.params.productId, (id) => id && load(), { immediate: true })

watchEffect(() => {
  document.title = state.value === 'ready' && product.value ? `${product.value.title} | HiveSpace` : 'HiveSpace'
})
onUnmounted(() => (document.title = 'HiveSpace'))

const text = (value: { vi: string; en: string }) => (locale.value === 'en' ? value.en : value.vi)
const states = computed(() => new Map(items.value.map((item) => [item.variantId, item.state])))
const variant = computed(() => (product.value ? chosenVariant(product.value.variants, choice.value) : undefined))
const everySoldOut = computed(
  () => availability.value === 'ready' && !!product.value && allSoldOut(product.value.variants, states.value),
)
const marks = computed(() =>
  product.value && availability.value === 'ready'
    ? soldOutValues(product.value.options, product.value.variants, choice.value, states.value)
    : [],
)
const chosenItem = computed(() => items.value.find((item) => item.variantId === variant.value?.variantId))
const badge = computed(() => {
  if (everySoldOut.value) return { tone: 'neutral' as const, label: t('product.soldOut') }
  if (availability.value !== 'ready') return undefined
  const item = chosenItem.value
  if (item?.state === 'in_stock') return { tone: 'success' as const, label: t('product.inStock') }
  if (item?.state === 'low_stock') return { tone: 'warning' as const, label: t('product.lowStock', { count: item.remaining }) }
  if (item?.state === 'sold_out') return { tone: 'neutral' as const, label: t('product.soldOut') }
  return undefined
})
// A variant without a stock record is as unknown as a failed request (BR-015-7).
const showFailure = computed(
  () =>
    availability.value === 'failed' ||
    (availability.value === 'ready' && !!variant.value && (chosenItem.value?.state ?? 'unknown') === 'unknown'),
)

const price = computed(() => {
  if (!product.value) return ''
  if (variant.value) return formatMoney(variant.value.price, locale.value)
  const { min, max } = product.value.priceRange
  const low = formatMoney(min, locale.value)
  return min.amount === max.amount ? low : `${low} – ${formatMoney(max, locale.value)}`
})
const unchosen = computed(() => (product.value?.options ?? []).filter((_, i) => !choice.value[i]).map((o) => o.name))
const unchosenNames = computed(() => new Intl.ListFormat(locale.value, { type: 'conjunction' }).format(unchosen.value))
const initials = computed(() =>
  (product.value?.shop.name ?? '')
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((word) => [...word][0])
    .join('')
    .toUpperCase(),
)
</script>

<template>
  <ErrorPage
    v-if="state === 'notFound'"
    code="404"
    :title="$t('product.notFoundTitle')"
    :message="$t('product.notFoundMessage')"
    :action-label="$t('errors.backHome')"
    action-href="/"
  />

  <Alert v-else-if="state === 'error'" variant="error" :title="$t('product.loadFailedTitle')" :message="$t('product.loadFailedMessage')">
    <template #action>
      <p v-if="errorCode" class="mb-2 text-xs text-text-muted">{{ errorCode }}</p>
      <Button variant="secondary" :start-icon="RefreshCw" @click="load">{{ $t('common.retry') }}</Button>
    </template>
  </Alert>

  <div v-else-if="state === 'loading' || !product" aria-busy="true" data-testid="product-loading">
    <span class="sr-only">{{ $t('product.loading') }}</span>
    <div class="grid gap-4 lg:grid-cols-12 lg:gap-8">
      <Skeleton class="mx-auto aspect-square w-full max-w-[480px] lg:col-span-5 lg:max-w-none" />
      <Card class="lg:col-span-7">
        <div class="space-y-4">
          <Skeleton class="h-5 w-2/5" />
          <Skeleton class="h-8 w-4/5" />
          <Skeleton class="h-8 w-4/5" />
          <Skeleton class="h-5 w-[30%]" />
          <Skeleton class="h-[38px] w-40" />
          <div v-for="row in 2" :key="row" class="flex gap-2">
            <Skeleton v-for="chip in 4" :key="chip" class="h-11 w-[72px]" />
          </div>
        </div>
      </Card>
    </div>
    <div class="mt-4 grid gap-4 lg:mt-8 lg:grid-cols-12 lg:gap-8">
      <Card v-for="(span, index) in ['lg:col-span-8', 'lg:col-span-4']" :key="index" :class="span">
        <div class="space-y-3">
          <Skeleton v-for="line in 3" :key="line" class="h-4 w-full" />
        </div>
      </Card>
    </div>
  </div>

  <div v-else>
    <div class="grid gap-4 lg:grid-cols-12 lg:gap-8">
      <!-- FEAT-036 replaces the placeholder with the gallery. -->
      <div class="lg:col-span-5">
        <div
          class="mx-auto flex aspect-square w-full max-w-[480px] flex-col items-center justify-center gap-2 rounded-xl border border-border-default bg-bg-subtle lg:sticky lg:top-[calc(var(--size-header-stf)+24px)] lg:max-w-none"
        >
          <ImageIcon class="size-12 text-text-muted" aria-hidden="true" />
          <p class="text-sm text-text-muted">{{ $t('product.noImage') }}</p>
        </div>
      </div>

      <Card class="min-w-0 lg:col-span-7">
        <div class="space-y-4">
          <p class="text-sm text-text-muted">{{ text(product.category.name) }}</p>
          <h1 class="break-words text-xl font-semibold text-text-primary sm:text-title-sm">{{ product.title }}</h1>
          <p class="flex items-center gap-2 text-sm text-text-muted">
            <Star class="size-4" aria-hidden="true" />{{ $t('product.noReviews') }}
          </p>

          <div ref="priceBlock" tabindex="-1" aria-live="polite" class="space-y-2">
            <div class="flex flex-col items-start gap-2 sm:flex-row sm:flex-wrap sm:items-center sm:gap-3">
              <p class="text-title-sm font-semibold tabular-nums text-commerce-price" data-testid="price">{{ price }}</p>
              <Badge v-if="badge" :tone="badge.tone" data-testid="availability">{{ badge.label }}</Badge>
              <Skeleton v-else-if="variant && availability === 'loading'" class="h-[22px] w-24" data-testid="availability-pending" />
            </div>
            <p v-if="everySoldOut && product.options.length" class="text-sm text-text-secondary">{{ $t('product.allSoldOut') }}</p>
            <p v-else-if="!everySoldOut && unchosen.length" class="text-sm text-text-secondary">
              {{ $t('product.choose', { names: unchosenNames }) }}
            </p>
          </div>

          <Alert
            v-if="showFailure"
            variant="error"
            :title="$t('product.availabilityFailedTitle')"
            :message="$t('product.availabilityFailedMessage')"
          >
            <template #action>
              <Button variant="secondary" :start-icon="RefreshCw" :loading="retrying" @click="retryAvailability">
                {{ $t('common.retry') }}
              </Button>
            </template>
          </Alert>

          <VariantSelector
            v-if="product.options.length"
            v-model="choice"
            :options="product.options"
            :sold-out="marks"
            :sold-out-label="$t('product.soldOut')"
          />

          <p class="flex items-center gap-2 text-sm text-text-secondary">
            <RotateCcw class="size-5 shrink-0 text-text-muted" aria-hidden="true" />
            {{ $t('product.returnWindow', { days: product.returnWindowDays }) }}
          </p>
        </div>
      </Card>
    </div>

    <div class="mt-4 grid gap-4 lg:mt-8 lg:grid-cols-12 lg:gap-8">
      <!-- The whole card opens the shop: the name is a link stretched over it (AC-011-3.1, technical-design D-6). -->
      <Card
        class="group relative min-w-0 transition duration-150 hover:shadow-md has-[a:focus-visible]:outline-2 has-[a:focus-visible]:outline-focus-ring lg:order-2 lg:col-span-4 lg:self-start"
        data-testid="shop-card"
      >
        <h2 class="mb-4 text-lg font-semibold text-text-primary">{{ $t('product.soldBy') }}</h2>
        <div class="flex items-center gap-3">
          <Avatar size="md" :initials="initials" />
          <div class="min-w-0 flex-1">
            <p class="break-words text-md font-semibold text-text-primary">
              <RouterLink
                :to="`/shops/${product.shop.id}`"
                class="after:absolute after:inset-0 after:rounded-xl group-hover:text-text-link-hover focus-visible:outline-none"
              >
                {{ product.shop.name }}
              </RouterLink>
            </p>
            <Badge>{{ $t(`product.sellerType.${product.shop.sellerType}`) }}</Badge>
          </div>
          <ChevronRight class="size-5 shrink-0 text-text-muted" aria-hidden="true" />
        </div>
      </Card>

      <div class="min-w-0 space-y-4 lg:order-1 lg:col-span-8">
        <Card v-if="product.attributes.length">
          <h2 class="mb-2 text-lg font-semibold text-text-primary">{{ $t('product.specifications') }}</h2>
          <dl>
            <div
              v-for="attribute in product.attributes"
              :key="attribute.attributeId"
              class="grid grid-cols-[minmax(0,2fr)_minmax(0,3fr)] gap-4 border-b border-border-default py-3 last:border-b-0"
            >
              <dt class="break-words text-sm text-text-muted">{{ text(attribute.name) }}</dt>
              <dd class="break-words text-sm text-text-primary">{{ attribute.values.map(text).join(', ') }}</dd>
            </div>
          </dl>
        </Card>
        <Card>
          <h2 class="mb-4 text-lg font-semibold text-text-primary">{{ $t('product.description') }}</h2>
          <p class="whitespace-pre-line break-words text-md text-text-primary" data-testid="description">{{ product.description }}</p>
        </Card>
      </div>
    </div>
  </div>
</template>
