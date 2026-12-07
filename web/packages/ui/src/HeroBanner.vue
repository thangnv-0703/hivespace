<script setup lang="ts">
/** The home page's one static banner (design.md §4.7): no carousel, no timers. The call to action comes in `action`. */
import authHex from './assets/auth/auth-hex.svg'

defineProps<{ title: string; body: string }>()
</script>

<template>
  <section class="rounded-xl bg-brand-950 px-6 py-10 text-text-on-brand md:grid md:grid-cols-[1fr_auto] md:items-center md:gap-8 md:px-12 md:py-12">
    <div>
      <h1 class="text-title-sm font-bold md:text-title-lg">{{ title }}</h1>
      <p class="mt-3 text-md text-brand-100">{{ body }}</p>
      <div class="mt-6"><slot name="action" /></div>
    </div>
    <img :src="authHex" alt="" aria-hidden="true" class="hidden w-65 md:block" />
  </section>
</template>
