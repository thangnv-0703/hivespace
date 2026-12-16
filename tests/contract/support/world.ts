import { setWorldConstructor, World } from '@cucumber/cucumber'
import { assertMatchesSpec } from './openapi.ts'
import type { RunningService } from './service.ts'

/** Per-scenario state shared by the steps of every service. */
export class ContractWorld extends World {
  service!: RunningService
  response?: Response
  body: any = undefined
  token?: string
  earlierToken?: string
  email = 'an@example.com'
  verificationEvents = 0
  /** The signed-in user's access token and id, set by the profile steps. */
  accessToken?: string
  userId?: string
  /** The Identity session cookie (`hs.idp=…`) of the signed-in user, so a new token can be issued after a role change. */
  idpCookie?: string
  /** FEAT-011: the id of the signed-in user's shop, and the body of the last public read of it (for owner/anonymous comparison). */
  publicShopId?: string
  anonymousShopBody?: unknown
  /** Another user's id, for spoofing and ownership checks (FEAT-009). */
  otherUserId?: string
  /** The sign-in code challenge in play and the code emailed for it (FEAT-006), plus the one before it. */
  challengeId?: string
  code?: string
  earlierChallengeId?: string
  earlierCode?: string
  /** FEAT-012: the product body being built, the seller (user and shop), the request key and the first create's body. */
  product?: any
  seller?: { userId: string; shopId: string; roles: string[] }
  idempotencyKey?: string
  firstProductBody?: any
  /** FEAT-013: the product in play, the ids its variants had when it was created, and the edit the editor holds. */
  productId?: string
  createdVariantIds: string[] = []
  edit?: any
  /** The last save's request key, and every bearer token the scenario's seller requests carried (TAC-013-6). */
  editKey?: string
  sentTokens: string[] = []
  /** The stored product just before the last change request, for "the stored product is unchanged". */
  storedBefore?: unknown

  async send(method: string, route: string, payload?: unknown, language?: string, bearer?: string | null, spoofedUserId?: string): Promise<void> {
    const headers: Record<string, string> = {}
    const token = bearer === undefined ? this.accessToken : bearer
    if (token) headers['authorization'] = `Bearer ${token}`
    if (payload !== undefined) headers['content-type'] = 'application/json'
    if (language) headers['accept-language'] = language
    if (spoofedUserId) headers['x-user-id'] = spoofedUserId
    await this.request(method, route, headers, payload)
  }

  /** Sends the request, keeps the response and its body, and checks both against the OpenAPI spec. */
  async request(method: string, route: string, headers: Record<string, string>, payload?: unknown): Promise<void> {
    this.response = await fetch(this.service.baseUrl + route, {
      method,
      headers,
      body: payload === undefined ? undefined : JSON.stringify(payload),
      redirect: 'manual',
    })
    const text = await this.response.text()
    this.body = text.length > 0 ? JSON.parse(text) : undefined
    assertMatchesSpec(method, route, this.response.status, this.body)
  }

  post(route: string, payload: unknown, language?: string) {
    return this.send('POST', route, payload, language)
  }

  get(route: string, language?: string, bearer?: string | null) {
    return this.send('GET', route, undefined, language, bearer)
  }

  put(route: string, payload: unknown, language?: string) {
    return this.send('PUT', route, payload, language)
  }
}

setWorldConstructor(ContractWorld)
