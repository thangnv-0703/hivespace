<script setup lang="ts">
// The home page's grid of every top-level category (AC-018-1.2, 1.7).
import { Alert, Button, CategoryTile, Skeleton } from '@hivespace/ui'
import { onMounted } from 'vue'
import { useI18n } from 'vue-i18n'
import { RouterLink } from 'vue-router'
import { useTopCategories } from './topCategories'

const { t, locale } = useI18n()
const categories = useTopCategories()
const grid = 'grid grid-cols-3 gap-3 sm:grid-cols-4 md:grid-cols-6 md:gap-4 lg:grid-cols-8 xl:grid-cols-10'

onMounted(categories.load)
</script>

<template>
  <section v-if="categories.status !== 'ready' || categories.items.length" id="categories" class="scroll-mt-40">
    <h2 id="categories-heading" tabindex="-1" class="mb-4 text-xl font-semibold focus:outline-none">{{ t('home.categories') }}</h2>
    <ul v-if="categories.status === 'ready'" :class="grid">
      <li v-for="category in categories.items" :key="category.id" data-testid="category-tile">
        <CategoryTile
          :name="locale === 'en' ? category.name.en : category.name.vi"
          :image-url="category.imageUrl"
          :to="`/categories/${category.id}`"
          :link-as="RouterLink"
        />
      </li>
    </ul>
    <Alert v-else-if="categories.status === 'error'" variant="error" :title="t('home.categoriesFailed')">
      <template #action><Button variant="secondary" @click="categories.load">{{ t('common.retry') }}</Button></template>
    </Alert>
    <div v-else :class="grid">
      <div v-for="n in 10" :key="n" class="flex flex-col items-center gap-2 p-3">
        <Skeleton class="size-16 md:size-20" />
        <Skeleton class="h-4 w-full" />
      </div>
    </div>
  </section>
</template>
