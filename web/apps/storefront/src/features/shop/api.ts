// The only file in this feature that imports the generated client (dev-standards §8.4).
import { getShop, type PublicShop } from '@hivespace/api-client/identity'
import { client } from '@hivespace/api-client/identity/client'

// Same origin as the page: the gateway serves the SPA and the API (ADR-0008).
client.setConfig({ baseUrl: globalThis.location?.origin ?? '' })

export type { PublicShop }

/** `null`: no such shop (unknown or malformed id), which is an outcome, not a failure. */
export async function fetchShop(shopId: string): Promise<PublicShop | null> {
  const { data, error } = await getShop({ path: { shopId } })
  if (data) return data
  if (error?.code === 'common.not_found') return null
  throw new Error(error?.code ?? 'common.internal')
}
