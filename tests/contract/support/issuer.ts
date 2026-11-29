import { createServer, type Server } from 'node:http'
import { generateKeyPairSync, randomUUID, sign, type KeyObject } from 'node:crypto'
import type { AddressInfo } from 'node:net'

// A stand-in for Identity when a service other than Identity validates bearer tokens (FEAT-012 D-4, T8): it serves OIDC
// discovery and a JWKS for a per-run ES256 key, and mints access tokens shaped like Identity's (sub, role, iss, exp; no aud).

export interface FakeIssuer {
  /** The issuer the service is configured to trust, with a trailing slash like Identity's. */
  issuer: string
  metadataAddress: string
  mint(claims: TokenClaims, options?: MintOptions): string
  stop(): Promise<void>
}

export interface TokenClaims {
  sub: string
  roles: string[]
}

export interface MintOptions {
  /** Seconds from now until expiry; negative mints an expired token. */
  expiresIn?: number
  /** Sign with a key the JWKS does not publish. */
  foreignKey?: boolean
}

const base64url = (value: Buffer | string) => Buffer.from(value).toString('base64url')

function jwt(key: KeyObject, kid: string, payload: Record<string, unknown>): string {
  const header = base64url(JSON.stringify({ alg: 'ES256', typ: 'at+jwt', kid }))
  const body = base64url(JSON.stringify(payload))
  const signature = sign('sha256', Buffer.from(`${header}.${body}`), { key, dsaEncoding: 'ieee-p1363' })
  return `${header}.${body}.${base64url(signature)}`
}

export async function startFakeIssuer(): Promise<FakeIssuer> {
  const { privateKey, publicKey } = generateKeyPairSync('ec', { namedCurve: 'P-256' })
  const foreign = generateKeyPairSync('ec', { namedCurve: 'P-256' }).privateKey
  const kid = randomUUID()
  const jwk = { ...publicKey.export({ format: 'jwk' }), kid, use: 'sig', alg: 'ES256' }

  let issuer = ''
  const server: Server = createServer((request, response) => {
    const send = (body: unknown) => {
      response.writeHead(200, { 'content-type': 'application/json' })
      response.end(JSON.stringify(body))
    }
    if (request.url === '/.well-known/openid-configuration') {
      send({ issuer, jwks_uri: `${issuer}.well-known/jwks`, id_token_signing_alg_values_supported: ['ES256'] })
    } else if (request.url === '/.well-known/jwks') {
      send({ keys: [jwk] })
    } else {
      response.writeHead(404).end()
    }
  })
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve))
  issuer = `http://127.0.0.1:${(server.address() as AddressInfo).port}/`

  return {
    issuer,
    metadataAddress: `${issuer}.well-known/openid-configuration`,
    mint({ sub, roles }, { expiresIn = 3600, foreignKey = false } = {}) {
      const now = Math.floor(Date.now() / 1000)
      // Identity writes a single role as a string and several as an array.
      const role = roles.length === 1 ? roles[0] : roles
      return jwt(foreignKey ? foreign : privateKey, kid, {
        iss: issuer,
        sub,
        role,
        jti: randomUUID(),
        iat: now - 60,
        nbf: now - 60,
        // An expired token is well past the default 5-minute clock skew.
        exp: expiresIn < 0 ? now - 3600 : now + expiresIn,
      })
    },
    stop: () => new Promise<void>((resolve) => server.close(() => resolve())),
  }
}
