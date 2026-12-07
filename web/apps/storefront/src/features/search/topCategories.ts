// The top categories, fetched once per app load and shared by the header strip and the home grid (design §5.5).
import { defineStore } from 'pinia'
import { ref } from 'vue'
import { fetchTopCategories, type TopCategory } from './api'

export const useTopCategories = defineStore('topCategories', () => {
  const items = ref<TopCategory[]>([])
  const status = ref<'idle' | 'loading' | 'ready' | 'error'>('idle')

  async function load() {
    if (status.value === 'loading' || status.value === 'ready') return
    status.value = 'loading'
    try {
      items.value = await fetchTopCategories()
      status.value = 'ready'
    } catch {
      status.value = 'error'
    }
  }

  return { items, status, load }
})
