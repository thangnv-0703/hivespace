import { markRaw, shallowReactive, type Component } from 'vue'

/**
 * Promise-based modals on the native `<dialog>` (ADR-0022, design.md §4.3). `openModal(Component, props)` renders the component
 * in `ModalHost` and resolves with what the component emits as `close`; closing without a result resolves `undefined`.
 */
export interface OpenModal {
  id: number
  component: Component
  props: Record<string, unknown>
  resolve: (result: unknown) => void
}

const stack = shallowReactive<OpenModal[]>([])
let nextId = 1

export const openModals: readonly OpenModal[] = stack

export function closeModal(id: number, result?: unknown) {
  const index = stack.findIndex((m) => m.id === id)
  if (index < 0) return
  const [modal] = stack.splice(index, 1)
  modal?.resolve(result)
}

export function useModal() {
  function openModal<T = unknown>(component: Component, props: Record<string, unknown> = {}): Promise<T | undefined> {
    return new Promise((resolve) => {
      stack.push({ id: nextId++, component: markRaw(component), props, resolve: resolve as (result: unknown) => void })
    })
  }

  return { openModal }
}
