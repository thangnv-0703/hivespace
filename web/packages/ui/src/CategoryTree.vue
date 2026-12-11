<script setup lang="ts" generic="N extends { id: number; isLeaf: boolean }">
/**
 * Sub-categories as disclosure navigation (design.md §4.7): nested lists of links, not `role="tree"`. A non-leaf row has
 * a toggle that loads its children the first time it opens. Every row starts closed.
 */
import { ChevronRight } from '@lucide/vue'
import { reactive, useId, type Component } from 'vue'
import Button from './Button.vue'
import Spinner from './Spinner.vue'

const props = defineProps<{
  nodes: N[]
  labelOf: (node: N) => string
  hrefOf: (node: N) => string
  loadChildren: (id: number) => Promise<N[]>
  expandLabel: (name: string) => string
  failedLabel: string
  retryLabel: string
  linkAs?: string | Component
}>()

interface Branch {
  open: boolean
  status: 'idle' | 'loading' | 'ready' | 'error'
  children: N[]
}

const id = useId()
const branches = reactive(new Map<number, Branch>()) as Map<number, Branch>
const branchOf = (node: N) => branches.get(node.id)
const linkAttrs = (to: string) => (props.linkAs ? { to } : { href: to })

async function load(node: N) {
  const branch = branches.get(node.id)!
  branch.status = 'loading'
  try {
    branch.children = await props.loadChildren(node.id)
    branch.status = 'ready'
  } catch {
    branch.status = 'error'
  }
}

function toggle(node: N) {
  if (!branches.has(node.id)) branches.set(node.id, { open: false, status: 'idle', children: [] })
  const branch = branches.get(node.id)!
  branch.open = !branch.open
  if (branch.open && branch.status === 'idle') void load(node)
}
</script>

<template>
  <ul>
    <li v-for="node in nodes" :key="node.id">
      <div class="flex min-h-11 items-center">
        <span v-if="node.isLeaf" class="size-11 shrink-0" aria-hidden="true" />
        <span v-else-if="branchOf(node)?.status === 'loading'" class="flex size-11 shrink-0 items-center justify-center">
          <Spinner size="sm" />
        </span>
        <Button
          v-else
          variant="ghost"
          icon-only
          :aria-label="expandLabel(labelOf(node))"
          :aria-expanded="branchOf(node)?.open ?? false"
          :aria-controls="`${id}-${node.id}`"
          @click="toggle(node)"
        >
          <ChevronRight :class="['size-4 transition-transform motion-reduce:transition-none', branchOf(node)?.open ? 'rotate-90' : '']" aria-hidden="true" />
        </Button>
        <component
          :is="linkAs ?? 'a'"
          v-bind="linkAttrs(hrefOf(node))"
          class="flex min-h-11 flex-1 items-center rounded text-sm text-text-secondary hover:text-text-primary focus-visible:outline-2 focus-visible:outline-focus-ring"
        >
          {{ labelOf(node) }}
        </component>
      </div>
      <div v-if="!node.isLeaf" :id="`${id}-${node.id}`" class="pl-4">
        <template v-if="branchOf(node)?.open">
          <CategoryTree
            v-if="branchOf(node)?.status === 'ready'"
            :nodes="branchOf(node)!.children"
            :label-of="labelOf"
            :href-of="hrefOf"
            :load-children="loadChildren"
            :expand-label="expandLabel"
            :failed-label="failedLabel"
            :retry-label="retryLabel"
            :link-as="linkAs"
          />
          <p v-else-if="branchOf(node)?.status === 'error'" class="flex items-center gap-2 text-xs text-feedback-error-fg">
            {{ failedLabel }}
            <Button variant="ghost" size="sm" @click="load(node)">{{ retryLabel }}</Button>
          </p>
        </template>
      </div>
    </li>
  </ul>
</template>
