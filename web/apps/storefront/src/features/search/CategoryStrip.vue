<script setup lang="ts">
// The top categories under the header on every storefront page (design.md §4.7 CategoryBar, FR-SRCH-004).
import { Button, CategoryBar, Skeleton } from '@hivespace/ui'
import { computed, onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import { useTopCategories } from './topCategories'

const { t, locale } = useI18n()
const categories = useTopCategories()
const items = computed(() =>
  categories.items.map((c) => ({ id: c.id, label: locale.value === 'en' ? c.name.en : c.name.vi, to: `/categories/${c.id}` })),
)

onMounted(categories.load)
</script>

<template>
  <div v-if="categories.status !== 'ready' || items.length" class="border-t border-border-default bg-bg-surface" data-testid="category-strip">
    <div class="mx-auto max-w-[var(--size-container)] px-4 md:px-6">
      <CategoryBar v-if="categories.status === 'ready'" :items="items" :nav-label="t('home.categories')" :link-as="RouterLink" />
      <div v-else-if="categories.status === 'error'" class="flex h-11 items-center gap-2 text-sm text-text-muted">
        {{ t('home.categoriesFailed') }}
        <Button variant="ghost" size="sm" @click="categories.load">{{ t('common.retry') }}</Button>
      </div>
      <div v-else class="flex h-11 items-center gap-4">
        <Skeleton v-for="n in 4" :key="n" class="h-4 w-18" />
      </div>
    </div>
  </div>
</template>
