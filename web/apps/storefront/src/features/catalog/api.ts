// The only file in this feature that imports the generated client (dev-standards §8.4).
import {
  getProduct,
  getProductAvailability,
  listCategories,
  type CategorySummary,
  type PublicProduct,
  type VariantAvailability,
} from '@hivespace/api-client/catalog'
import { client } from '@hivespace/api-client/catalog/client'

// Same origin as the page: the gateway serves the SPA and the API (ADR-0008).
client.setConfig({ baseUrl: globalThis.location?.origin ?? '' })

export type { CategorySummary, PublicProduct, VariantAvailability }

export async function fetchCategories(): Promise<CategorySummary[]> {
  const { data, error } = await listCategories()
  if (error || !data) throw new Error(error?.code ?? 'common.internal')
  return data.items
}

/** `null`: the product is not on sale (unknown, malformed or Inactive), which is an outcome, not a failure. */
export async function fetchProduct(productId: string): Promise<PublicProduct | null> {
  const { data, error } = await getProduct({ path: { productId } })
  if (data) return data
  if (error?.code === 'common.not_found') return null
  throw new Error(error?.code ?? 'common.internal')
}

export async function fetchAvailability(productId: string): Promise<VariantAvailability[] | null> {
  const { data, error } = await getProductAvailability({ path: { productId } })
  if (data) return data.items
  if (error?.code === 'common.not_found') return null
  throw new Error(error?.code ?? 'common.internal')
}
