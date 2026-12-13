# Cookie security

> Related: [csrf](csrf.md) · [bff-pattern](bff-pattern.md) · [sso](sso.md) · [session-revocation](session-revocation.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-003](../features/FEAT-003-change-password.md), [FEAT-004](../features/FEAT-004-google-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A session cookie is a key to someone's account, and its **attributes** tell the browser who may read it, where to send
it and when to throw it away.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Cookie** | A name and value the server asks the browser to keep. The browser sends it back by itself. |
| **XSS** | Cross-site scripting: an attacker's JavaScript runs inside your page. |
| **CSRF** | Another site makes the browser send a request to yours, with your cookies. See [csrf](csrf.md). |
| **Host** | `seller.hivespace.vn`. |
| **Site** | The registrable domain plus the scheme: `https://hivespace.vn`. Both HiveSpace hosts are the **same site**. |
| **Origin** | Scheme, host and port together. Stricter than site: the two hosts are **different origins**. |
| **Top-level navigation** | The address bar changes: a link click, a redirect. Not an image or a `fetch`. |

## The story: life without it

Nam's shop sets its login cookie like this:

```http
Set-Cookie: session=an-123
```

1. **Guessable.** Mallory changes it to `an-124` and is another user.
2. **Readable.** A product review contains a script. It runs `document.cookie` and sends every visitor's session away.
3. **Visible.** An opens the site over plain `http` in a café. Anyone on the Wi-Fi reads the cookie.
4. **Sent everywhere.** A page on another site posts a form to the shop. The browser attaches the cookie.

What we want instead: a value nobody can forge, that scripts cannot read, that travels only over HTTPS, and that other
sites cannot use.

## The idea in plain words

A hotel key card.

| Key card | Cookie |
| :-- | :-- |
| The number on it is random, not your room number | The value is random or encrypted |
| It is sealed, you cannot read the chip | `HttpOnly`: scripts cannot read it |
| Carried only inside the hotel | `Secure`: only over HTTPS |
| Opens your floor only | `Path` and no `Domain`: one host |
| Does not work when a stranger pushes your hand to the door | `SameSite` |
| Stops working at check-out time | `Max-Age` / `Expires`, plus a server-side check |

## Step by step, with real messages

### 1. The server sets it

After a successful sign-in, outside development:

```http
HTTP/1.1 200 OK
Set-Cookie: hs.idp=CfDJ8N...FAKE; path=/; secure; samesite=lax; httponly
```

| Attribute | What it does | Why it is there |
| :-- | :-- | :-- |
| value `CfDJ8N…` | Encrypted and signed by ASP.NET Data Protection | The browser holds it but cannot read or change it |
| `HttpOnly` | `document.cookie` does not show it | XSS cannot **steal** it |
| `Secure` | Sent only over HTTPS | Nobody on the network reads it |
| `SameSite=Lax` | Not sent on cross-site POSTs, images or `fetch`; sent on top-level GET links | Blocks most CSRF but keeps links and redirects working |
| `Path=/` | Sent to all paths of the host | Identity is reached on several paths |
| no `Domain` | **Host-only**: `hivespace.vn` gets it, `seller.hivespace.vn` does not | Smaller reach. Adding `Domain` makes it **wider**, not stricter |
| no `Max-Age` | A browser-session cookie | The expiry that counts is inside the encrypted value: 7 days |

### 2. The browser sends it

```http
GET /connect/authorize?client_id=hivespace-seller HTTP/1.1
Host: hivespace.vn
Cookie: hs.idp=CfDJ8N...FAKE
```

Only the name and value come back, never the attributes. The server cannot see how a cookie was set.

### 3. The browser decides by request type

The same cookie, when the page on screen is `https://evil.example`:

| Request to `hivespace.vn` | `Strict` | `Lax` | `None; Secure` |
| :-- | :-- | :-- | :-- |
| The user clicks a link (top-level GET) | not sent | **sent** | sent |
| A form POST | not sent | not sent | sent |
| `<img>`, `<iframe>`, `fetch` | not sent | not sent | sent, unless third-party cookies are blocked |

### 4. The server removes it

```http
Set-Cookie: hs.idp=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/
```

Deleting a cookie means setting it again in the past, with the **same name, path and domain**. It clears this browser
only. A copy someone made earlier still works unless the server also checks something.

## Worked example

Google sends the user back to HiveSpace with a redirect (FEAT-004). Which `SameSite` value lets the correlation cookie
return?

| Setting | Callback is a top-level GET (`response_mode=query`) | Callback is a cross-site POST (`form_post`) |
| :-- | :-- | :-- |
| `Strict` | not sent → sign-in fails | not sent → fails |
| `Lax` | **sent** → works | not sent → fails |
| `None; Secure` | sent → works, HTTPS needed | sent → works, HTTPS needed |

Local development uses plain `http`, where a browser drops `SameSite=None` without `Secure`. HiveSpace therefore picks
`query` and `Lax`. The two settings are one decision.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| `HttpOnly` stops XSS | It stops **reading** the cookie. The script can still send requests as the user. |
| `Domain=hivespace.vn` limits the cookie to that host | It adds every subdomain. Leave it out for one host. |
| `SameSite=Lax` makes CSRF impossible | Sibling subdomains are same-site, and GETs still carry the cookie. |
| Cookies are separate per port | They are not: `localhost:5080` and `localhost:3000` share them. |
| Encrypting a cookie stops theft | A copied cookie works as it is, encrypted or not. |
| Sign-out kills stolen copies | Only with a server-side check or a short lifetime. |

## Try it yourself

1. Sign in on the storefront and open DevTools → Application → Cookies. For each `hs.*` cookie read HttpOnly, Secure,
   SameSite and Path. Why is `Secure` empty locally?
2. In the Console run `document.cookie`. Which `hs.*` names appear?
3. Start Google sign-in with "Preserve log" on and find `hs.ext`: which path does it have, and when is it removed?

# Part 2 — Reference and interview

## Variants and when to use each

| Variant | Use when | Avoid when |
| :-- | :-- | :-- |
| Random id, data on the server | You want instant revocation and tiny cookies | You cannot run a session store |
| Encrypted cookie holding the session (HiveSpace) | No session store wanted; shared keys available | The payload is large (browsers allow about 4 KB per cookie), or you need instant revocation |
| `SameSite=Strict` | A second cookie required only for sensitive actions | The main session: links from email would look signed out |
| `SameSite=Lax` | The default for sessions | Cross-site POST callbacks |
| `SameSite=None; Secure` | Real third-party embedding | Everything else |
| `__Host-` name prefix | Production sessions. The browser enforces Secure, Path=/ and no Domain | Plain-http development with the same name |

## Security and pitfalls

- **Session fixation.** Always issue a **new** value at sign-in, so a value planted earlier is worthless. An encrypted
  cookie built at sign-in does this by construction.
- **Cookie tossing.** A sibling subdomain can set a cookie with `Domain=` and the same name. `__Host-` prevents it.
- **Lost keys.** If each server instance has its own encryption key, users are signed out at random. Share the keys.
- **Passing cookies on.** A proxy that forwards all cookies gives every service the session. Strip them.
- **Too big.** Tokens inside cookies grow. ASP.NET splits them into chunks; servers also limit the total header size.

## Compared with neighbours

| | HttpOnly cookie | `localStorage` |
| :-- | :-- | :-- |
| JavaScript can read it | No | **Yes**, so XSS steals it |
| Sent automatically | Yes, so CSRF must be handled | No |
| Good for | Sessions | Harmless preferences (HiveSpace keeps `hs-locale` there) |

| | Same origin | Same site |
| :-- | :-- | :-- |
| Compares | Scheme, host, port | Scheme and registrable domain |
| `hivespace.vn` and `seller.hivespace.vn` | No | **Yes** |
| Used by | CORS, `fetch`, storage | `SameSite` cookies |

## Applied in HiveSpace

| Cookie | Holds | Path, lifetime | Code |
| :-- | :-- | :-- | :-- |
| `hs.bff.stf`, `hs.bff.sel` | App session and tokens | `/`, absolute 7 days, no sliding | [GatewayAuth.cs:53-64](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L53) |
| `hs.idp` | IdP session: `sub`, `auth_time`, `amr`, `pwd_at` | `/`, 7 days | [Program.cs:23-35](../../../services/identity/src/Identity.Api/Program.cs#L23) |
| `hs.ext` | Four validated Google claims | `/connect/external`, 10 minutes, read once | [ExternalLoginSetup.cs:47-56](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L47) |

- All are `HttpOnly`, `SameSite=Lax`, host-only, and `Secure` outside development.
- **Shared keys:** the gateway stores its Data Protection keys in blob storage, so every instance reads the same cookies
  ([GatewayAuth.cs:185-196](../../../gateway/src/Gateway/Auth/GatewayAuth.cs#L185)).
- **Not passed on:** the gateway strips `hs.bff*` before proxying, but lets `hs.idp` through to Identity
  ([GatewayTransforms.cs:50-66](../../../gateway/src/Gateway/Proxy/GatewayTransforms.cs#L50)).
- **FEAT-003:** a stolen `hs.idp` stops working after a password change, because of the `pwd_at` stamp.
- **FEAT-004:** correlation and nonce cookies were moved from the handler's default `None` to `Lax`
  ([ExternalLoginSetup.cs:97-101](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L97)).

**Not done:** the names do not use `__Host-`. They would qualify in production (host-only, `/`, Secure), but local http
would need a different name.

## Interview questions

1. **Which attributes do you set on a session cookie, and what does each stop?**
   <details><summary>Answer</summary>

   **HttpOnly** (script theft), **Secure** (network sniffing), **SameSite=Lax** (most CSRF), **no Domain** (other
   subdomains), a limited lifetime, and a random or encrypted value. In production add the **`__Host-`** prefix so the
   browser enforces Secure, Path=/ and host-only.
   </details>

2. **Lax, Strict or None?**
   <details><summary>Answer</summary>

   **Lax** for sessions: cross-site POSTs and sub-requests do not carry it, but links and login redirects work.
   **Strict** breaks arriving from an email link. **None** needs Secure and is for real third-party use. The choice is
   tied to the login flow: a `form_post` callback needs None, a `query` callback works with Lax.
   </details>

3. **Your cookies are HttpOnly. What can XSS still do?**
   <details><summary>Answer</summary>

   Act as the user while the page is open: call the API (same origin, cookies attached, custom headers allowed) and read
   the answers. It cannot copy the session to use later from another machine. So HttpOnly limits the damage; output
   encoding and a content security policy prevent the bug.
   </details>

4. **Does SameSite protect the storefront from a hacked `seller.hivespace.vn`?**
   <details><summary>Answer</summary>

   No. Both are the same **site**, so SameSite cookies are sent. What still protects it: they are different **origins**,
   so a custom-header rule with no CORS blocks writes, and host-only cookies are not readable across hosts.
   </details>

5. **You run three gateway instances and users are randomly signed out. First guess?**
   <details><summary>Answer</summary>

   Each instance encrypts cookies with its own key, so a cookie from one is garbage to another. Share the Data Protection
   key ring and set the same application name. HiveSpace keeps the keys in blob storage for this reason.
   </details>

## References

- [MDN: Using HTTP cookies](https://developer.mozilla.org/en-US/docs/Web/HTTP/Guides/Cookies) — the friendliest overview of every attribute.
- [RFC 6265](https://www.rfc-editor.org/rfc/rfc6265) and the [6265bis draft](https://datatracker.ietf.org/doc/draft-ietf-httpbis-rfc6265bis/) — the standard, and the revision that defines `SameSite` and `__Host-`.
- [OWASP Session Management Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html) — session ids, fixation, lifetimes.
- [ASP.NET Core: SameSite cookies](https://learn.microsoft.com/aspnet/core/security/samesite) — how the framework sets them, including the OIDC handler.
