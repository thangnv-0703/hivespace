<script setup lang="ts">
// Puts the search feature's grid and feed into the home page (features do not import each other).
import { HomePage } from '@/features/home'
import { CategoryGrid, NewestFeed } from '@/features/search'
</script>

<template>
  <HomePage>
    <template #categories><CategoryGrid /></template>
    <template #feed><NewestFeed /></template>
  </HomePage>
</template>
