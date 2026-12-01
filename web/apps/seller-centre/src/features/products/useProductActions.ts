// What the list and the editor share: leaving for sign-in or the guard, and deactivating or reactivating a product
// (ui-design SCR-SEL-003 *row action states*, SCR-SEL-004 *status change*).
import { ConfirmModal, useModal } from '@hivespace/ui'
import { useI18n } from 'vue-i18n'
import { useRouter } from 'vue-router'

import { saveStatus, type ProductStatus, type ProductStatusResult } from './api'
import { changeProblem, type ChangeProblem } from './model'
import { useProductsSession } from './sessionPort'

export type StatusOutcome = { ok: true; result: ProductStatusResult } | { ok: false; problem: ChangeProblem }

export function useProductActions() {
  const { t } = useI18n()
  const router = useRouter()
  const session = useProductsSession()
  const { openModal } = useModal()

  /** Handles a `401` or `403`, as the other seller pages do; false for any other problem. */
  async function leftTheSession(problem: ChangeProblem, returnUrl: string) {
    if (problem.kind === 'signedOut') {
      session.markSignedOut()
      globalThis.location.assign(`/bff/login?returnUrl=${encodeURIComponent(returnUrl)}`)
      return true
    }
    if (problem.kind === 'forbidden') {
      await session.refresh()
      await router.replace('/')
      return true
    }
    return false
  }

  /** Deactivating asks first (AC-013-4.1); reactivating does not. `undefined` means nothing is left to show. */
  async function changeStatus(
    product: { productId: string; title: string },
    status: ProductStatus,
    options: { returnUrl: string; onStart?: () => void },
  ): Promise<StatusOutcome | undefined> {
    if (status === 'inactive') {
      const confirmed = await openModal<boolean>(ConfirmModal, {
        title: t('products.status.deactivateTitle', { title: product.title }),
        body: t('products.status.deactivateBody'),
        cancelLabel: t('products.status.keep'),
        confirmLabel: t('products.status.deactivate'),
      })
      if (!confirmed) return undefined
    }
    options.onStart?.()
    const result = await saveStatus(product.productId, status)
    if (result.ok) {
      session.notify({ variant: 'success', title: t(status === 'inactive' ? 'products.status.deactivated' : 'products.status.reactivated') })
      return { ok: true, result: result.data }
    }
    const problem = changeProblem(result.failure)
    if (await leftTheSession(problem, options.returnUrl)) return undefined
    return { ok: false, problem }
  }

  return { leftTheSession, changeStatus, notify: session.notify }
}
