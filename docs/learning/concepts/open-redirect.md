# Open redirect

> Related: [auth-attack-defences](auth-attack-defences.md) · [oauth2](oauth2.md) · [federated-login](federated-login.md) · [bff-pattern](bff-pattern.md)
> Applied in: [FEAT-001](../features/FEAT-001-register-and-sign-in.md), [FEAT-004](../features/FEAT-004-google-sign-in.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

An open redirect is a page on **your** trusted site that will send the browser to **any** address an attacker writes in
the link.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Redirect** | An answer (302) that says "go to this address instead", in the `Location` header. |
| **returnUrl** | A parameter that remembers where the user was, to send them back after sign-in. |
| **Absolute URL** | Starts with a scheme: `https://evil.example/x`. |
| **Protocol-relative URL** | Starts with `//`: `//evil.example/x`. Keeps the scheme, **changes the host**. |
| **Local path** | Starts with one `/`: `/orders`. Stays on the same host. |
| **Phishing** | Tricking someone into typing secrets on a fake page. |

## The story: life without it

Linh gets an email: "Your order has a problem." The link is
`https://shop.example/login?returnUrl=https://sh0p.example/login`.

1. The link really starts with `shop.example`. Her mail filter and her eyes trust it.
2. She signs in on the **real** page.
3. The shop helpfully sends her to `returnUrl`, which is Mallory's copy of the page.
4. The copy says "Wrong password, please try again." She types it again.

The real site delivered her to the fake one. What we want instead: after sign-in go back to where she was, but only ever
**inside our own site**.

## The idea in plain words

A hotel porter walks guests wherever a card in their hand says.

| Porter | Redirect |
| :-- | :-- |
| The card with an address | `returnUrl` |
| Walks to any address in town | Open redirect |
| "I only go to rooms in this hotel" | Local paths only |
| "Anything else: back to the lobby" | Fall back to `/` |

## Step by step, with real messages

### 1. A normal sign-in link

```http
GET /bff/login?returnUrl=%2Fprofile%3Ftab%3D1 HTTP/1.1
Host: hivespace.vn
```

`/profile?tab=1` is a local path, so after sign-in the gateway redirects there.

### 2. The attack

```http
GET /bff/login?returnUrl=%2F%2Fevil.example HTTP/1.1
Host: hivespace.vn
```

The value `//evil.example` starts with `/`, so a naive check accepts it. The gateway rejects it, and after sign-in:

```http
HTTP/1.1 302 Found
Location: /
```

| Check in `LocalPath.OrHome` | Stops |
| :-- | :-- |
| First character is `/` | `https://evil.example`, `javascript:…` |
| Not `//` | Protocol-relative URLs |
| Not `/\` | Browsers read `\` as `/`, so this is `//` again |
| No CR or LF | Adding extra headers to the response |
| Otherwise `/` | A safe default instead of an error |

## Worked example

What a browser does with each value (computed with the WHATWG URL parser in Node, base `http://localhost:5080`):

| `returnUrl` | Where the browser goes | Accepted by the gateway check? |
| :-- | :-- | :-- |
| `/products` | `http://localhost:5080/products` | yes |
| `https://evil.example` | `https://evil.example/` | no |
| `//evil.example` | `http://evil.example/` | no |
| `/\evil.example` | `http://evil.example/` | no |
| `/%2F/evil.example` | `http://localhost:5080/%2F/evil.example` | yes, harmless |
| `/⇥/evil.example` (a real tab) | `http://evil.example/` | **yes** |

The last row is worth a pause. URL parsers **delete tabs**, so `/⇥/` becomes `//`. The check does not look for tabs. Is
HiveSpace open? We tried the same rule on a small Kestrel app:

```text
GET /go?returnUrl=%2F%09%2Fevil.example
302 Location: /%09/evil.example
```

ASP.NET Core's `Response.Redirect` percent-encodes the tab, so the browser stays on our host. The hole is closed by the
framework, not by our rule. That is luck you should know about: the same check in front of `location.assign()` in
JavaScript would fail.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Checking "starts with `/`" is enough | `//evil.example` starts with `/`. |
| Checking "contains our domain" is enough | `https://evil.example/?hivespace.vn` and `https://hivespace.vn.evil.example` contain it. |
| It is only a nuisance | It lends your domain to phishing, and in OAuth it can leak codes or tokens. |
| Only redirects from the server count | `window.location = param` in JavaScript is the same bug, and adds `javascript:` URLs. |
| Encoding the value makes it safe | It is decoded again before use. |

## Try it yourself

1. With the AppHost running, open `http://localhost:5080/bff/login?returnUrl=//example.com` and sign in. Where do you
   land?
2. In a browser Console run `new URL('/\\evil.example', location.href).href`. Predict it first.
3. Open [AuthTests.cs](../../../gateway/tests/Gateway.Tests/AuthTests.cs) around line 159. Which case from the table
   above is missing?

# Part 2 — Reference and interview

## Variants and when to use each

| Defence | Use when | Avoid when |
| :-- | :-- | :-- |
| Fixed target, no parameter | You can live without "go back" | Users lose their place |
| Local paths only (HiveSpace gateway) | One app, one host | You must return to another host |
| Allow-list of exact paths (HiveSpace Identity) | One known next step | Many valid targets |
| Allow-list of exact absolute URLs | Several known apps, OAuth `redirect_uri` | |
| A key (`?next=orders`) mapped on the server | A few named targets | Deep links |
| Store the URL server-side, pass only an id | Complex flows | Simple sites |

## Security and pitfalls

- **Writing your own URL parser.** Attackers use the difference between your parser and the browser's. Parse with a real
  URL library, resolve against your own origin, then compare the **origin**.
- **Validating in one place, using in another.** Check at the moment of redirecting, on the server.
- **Prefix matches.** `StartsWith("/connect/authorize")` also accepts `/connect/authorizeX`. Check the next character too.
- **OAuth `redirect_uri`.** Compare the whole string. A loose match sends the authorization code to the attacker.
- **Error paths.** Failure pages often redirect as well, with less checking.

## Compared with neighbours

| | Open redirect | SSRF | XSS |
| :-- | :-- | :-- | :-- |
| Who follows the address | The user's **browser** | **Your server** | The browser runs code |
| Typical harm | Phishing, leaked codes | Access to internal systems | Full control of the page |
| Defence | Local-path rule | Allow-list and network rules | Encoding, CSP |

## Applied in HiveSpace

**FEAT-001, gateway.** `/bff/login` passes `returnUrl` through `LocalPath.OrHome`
([BffEndpoints.cs:105-117](../../../gateway/src/Gateway/Auth/BffEndpoints.cs#L105)), tested with absolute,
protocol-relative and backslash values. After sign-out the target comes from **configuration**, never from the Host header
(lines 68-74).

**FEAT-001, Identity.** `SafeRedirect` is stricter: only `/connect/authorize`, followed by the end, `?` or `/`
([SignInHandler.cs:68-78](../../../services/identity/src/Identity.Application/Features/Registration/SignInHandler.cs#L68)).
The sign-in page has exactly one valid next step, so an allow-list of one is right.

**FEAT-004.** The Google start endpoint uses the same rule before it stores the value in the protected `state`, and the
error redirect escapes it ([ExternalFailure.cs](../../../services/identity/src/Identity.Api/External/ExternalFailure.cs)).
The `redirect_uri` sent to Google is built from the configured issuer, not from the request.

## Interview questions

1. **What is an open redirect and why care? No data is stolen.**
   <details><summary>Answer</summary>

   Your site redirects to an address from the request without checking it. It gives a phishing link a **trusted domain**,
   gets past filters, and in OAuth it can be chained to leak an authorization code. Users did everything right and still
   ended on the attacker's page.
   </details>

2. **How do you validate a `returnUrl`?**
   <details><summary>Answer</summary>

   Best: do not accept URLs at all, only local paths. The value must start with one `/`, not `//` or `/\`, with no
   control characters. Safer still: resolve it with a real URL parser against your own origin and require the same origin.
   On failure go to a default page. If only one target is valid, allow only that one.
   </details>

3. **Why is `//evil.example` dangerous, and `/\evil.example`?**
   <details><summary>Answer</summary>

   `//host` is a protocol-relative URL: same scheme, new host. For http URLs browsers treat a backslash as a slash, so
   `/\` behaves the same. Both pass a "starts with slash" test.
   </details>

4. **Your check misses tabs, which browsers strip. Are you vulnerable?**
   <details><summary>Answer</summary>

   In HiveSpace no, and we tested it: `Response.Redirect` encodes the tab as `%09`, so the browser sees a normal path. But
   the rule itself is incomplete and depends on that behaviour. I would reject all control characters, or compare the
   parsed origin, and add the case to the test table.
   </details>

5. **How does this connect to OAuth?**
   <details><summary>Answer</summary>

   `redirect_uri` is a redirect target that receives a **code**. If the server matches it loosely, or if an allowed page
   is itself an open redirect, the code can travel to the attacker. So servers compare the exact string (RFC 9700), and
   PKCE makes a stolen code useless.
   </details>

## References

- [OWASP Unvalidated Redirects and Forwards Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Unvalidated_Redirects_and_Forwards_Cheat_Sheet.html) — defences with examples.
- [CWE-601](https://cwe.mitre.org/data/definitions/601.html) — the formal description.
- [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700) — OAuth security: exact `redirect_uri` matching and open redirectors.
- [WHATWG URL Standard](https://url.spec.whatwg.org/) — why tabs vanish and backslashes count as slashes.
- [ASP.NET Core: prevent open redirects](https://learn.microsoft.com/aspnet/core/security/preventing-open-redirects) — `LocalRedirect` and `IsLocalUrl`.
