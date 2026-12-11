<script setup lang="ts">
// SCR-STF-001: the banner, then the category grid and the newest feed, which the app shell puts into the slots.
import { Button, HeroBanner } from '@hivespace/ui'
import { ArrowDown } from '@lucide/vue'

function browse() {
  const calm = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches
  document.getElementById('categories')?.scrollIntoView?.({ behavior: calm ? 'auto' : 'smooth' })
  document.getElementById('categories-heading')?.focus({ preventScroll: true })
}
</script>

<template>
  <div class="space-y-6 md:space-y-10">
    <HeroBanner :title="$t('home.title')" :body="$t('home.subtitle')">
      <template #action>
        <Button variant="secondary" size="lg" :end-icon="ArrowDown" @click="browse">{{ $t('home.browseCategories') }}</Button>
      </template>
    </HeroBanner>
    <slot name="categories" />
    <slot name="feed" />
  </div>
</template>
