<script setup lang="ts">
/**
 * The top of a shop's public page (design.md §4.7 ShopHeader): a plain brand band, the first letter of the name as the logo, the
 * name, the declared seller type, a few facts and the description as text. FEAT-036 puts the real cover and logo here.
 */
import { monthAndYear } from '@hivespace/core'
import { Avatar, Badge, Skeleton } from '@hivespace/ui'
import { Calendar, MapPin, Package } from '@lucide/vue'
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import type { PublicShop } from '../api'

const props = defineProps<{
  shop: PublicShop
  /** A number once known, `undefined` while the products load, `null` when they failed (the count is left out). */
  productCount?: number | null
}>()
const { t, locale } = useI18n()

const letter = computed(() => [...props.shop.name.trim()][0]?.toUpperCase() ?? '')
const province = computed(() => (props.shop.province ? props.shop.province.name[locale.value === 'en' ? 'en' : 'vi'] : null))
const joined = computed(() => t('shop.joined', monthAndYear(props.shop.joinedAt, locale.value)))
</script>

<template>
  <section class="overflow-hidden rounded-xl border border-border-default bg-bg-surface shadow-sm" data-testid="shop-header">
    <div class="h-24 bg-brand-500 md:h-40" aria-hidden="true" data-testid="shop-band" />
    <div class="px-4 pb-4 md:px-6 md:pb-6">
      <div class="-mt-8 mb-3 w-fit rounded-full border-4 border-bg-surface" aria-hidden="true" data-testid="shop-logo">
        <Avatar size="2xl" :initials="letter" />
      </div>
      <div class="flex flex-wrap items-center gap-x-3 gap-y-2">
        <h1 class="break-words text-xl font-semibold text-text-primary sm:text-title-sm">{{ shop.name }}</h1>
        <Badge>{{ t(`shop.sellerType.${shop.sellerType}`) }}</Badge>
      </div>
      <ul class="mt-3 flex flex-wrap gap-x-6 gap-y-2 text-sm text-text-secondary">
        <li v-if="province" class="flex items-center gap-1.5" data-testid="shop-province">
          <MapPin class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
          <span class="sr-only">{{ t('shop.location') }}: </span>{{ province }}
        </li>
        <li v-if="productCount !== null" class="flex items-center gap-1.5" data-testid="shop-count">
          <Package class="size-4 shrink-0 text-text-muted" aria-hidden="true" />
          <Skeleton v-if="productCount === undefined" class="h-4 w-20" />
          <template v-else>{{ t('shop.productCount', { total: productCount }) }}</template>
        </li>
        <li class="flex items-center gap-1.5" data-testid="shop-joined">
          <Calendar class="size-4 shrink-0 text-text-muted" aria-hidden="true" />{{ joined }}
        </li>
      </ul>
      <p v-if="shop.description" class="mt-4 max-w-3xl whitespace-pre-line break-words text-md text-text-primary" data-testid="shop-description">
        {{ shop.description }}
      </p>
    </div>
  </section>
</template>
