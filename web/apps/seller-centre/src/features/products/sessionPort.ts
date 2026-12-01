import type { ToastData } from '@hivespace/ui'
import { inject, type InjectionKey } from 'vue'

/**
 * What the product pages need from the session, supplied by the app (features never import each other, dev-standards §8.4):
 * `App.vue` provides it from the auth feature's session store.
 */
export interface ProductsSession {
  /** Forces a token refresh so the roles are current (a 403 means the Seller role is gone). */
  refresh(): Promise<void>
  /** A call answered 401: the session is gone. */
  markSignedOut(): void
  /** Shows a toast in the app's stack. */
  notify(toast: Omit<ToastData, 'id'>): void
}

export const productsSessionKey: InjectionKey<ProductsSession> = Symbol('products-session')

export function useProductsSession(): ProductsSession {
  const session = inject(productsSessionKey)
  if (!session) throw new Error('productsSessionKey is not provided; App.vue must provide it.')
  return session
}
