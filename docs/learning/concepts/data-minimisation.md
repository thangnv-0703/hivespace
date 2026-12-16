# Data minimisation

> Related: [event-carried-state-transfer](event-carried-state-transfer.md) · [audit-logging](audit-logging.md) · [federated-login](federated-login.md) · [one-time-codes](one-time-codes.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md), [FEAT-004](../features/FEAT-004-google-sign-in.md), [FEAT-005](../features/FEAT-005-account-hardening.md), [FEAT-006](../features/FEAT-006-email-code-sign-in.md), [FEAT-011](../features/FEAT-011-public-shop-page.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

Collect, store, share and log **only the personal data you need**, and delete it when you no longer need it, because data
you do not have cannot leak.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Personal data** | Anything about a person who can be identified: name, email, phone, but also an IP address. |
| **Purpose** | The concrete reason you need a field. |
| **Retention** | How long you keep something. |
| **Pseudonym** | A stand-in such as a user id or a hash. Less direct, but still linkable. |
| **Anonymous** | Nobody can link it back to a person. Much harder than it sounds. |
| **Breach** | Data reaching people who should not have it. |
| **Projection** | A query that asks the database for some columns only (`SELECT name, city`), instead of the whole row (`SELECT *`). |
| **View model / DTO** | A class made only to be sent in a response. It has exactly the fields the caller may see. |

## The story: life without it

A shop asks for everything at registration: phone, birthday, ID number. "Marketing may want it."

1. The profile event carries all fields, so five services now store the birthday.
2. The web server logs full request bodies, "for debugging".
3. The logs are copied to a tool that forty people can open.
4. The tool is breached. The shop must tell every customer that their ID number is out, a number it **never used**.

What we want instead: for every field and every copy, an answer to "what for?" and "until when?".

## The idea in plain words

| Packing for a weekend | Data |
| :-- | :-- |
| Take what you will wear | Collect what a feature uses |
| Leave the family papers at home | No ID numbers "just in case" |
| Give the hotel your name, not your diary | Share only needed fields with other services |
| Throw away the train ticket afterwards | Retention and deletion |
| A lost small bag hurts less | A smaller breach |

## Step by step, with real messages

Five moments where data can be cut: **in, between, at rest, out to logs, out to the public**.

### 1. In: take less from others

Google's ID token holds several claims. HiveSpace keeps four and drops the rest:

```json
{"sub":"fake-google-sub-1","email":"an@example.com","email_verified":true,"name":"An Nguyen",
 "picture":"https://example.com/p.jpg","locale":"vi","hd":"example.com"}
```

| Claim | Kept? | Purpose |
| :-- | :-- | :-- |
| `sub` | yes | Recognise the account next time |
| `email`, `email_verified` | yes | Create or link the account |
| `name` | yes | First display name |
| `picture`, `locale`, `hd` | **no** | No feature uses them |

### 2. Between: share less

`UserProfileChanged` has `userId`, `email`, `displayName`, `language`. The schema ends with
`"additionalProperties": false`, so adding a phone number fails a test instead of passing a review.

### 3. At rest: store less

A sign-in code request needs to find the challenge for an address. It stores a **hash** of the address:

```text
email_hash = SHA-256(normalised email)     no plain email in the table
```

and a background job deletes the row one day after it expires.

### 4. Out: log less

```text
Password set: user 0193a1b2-0000-7000-8000-0000000000aa
```

The id is enough for support to find the account. No email, no password, no token.

### 5. Out to the public: show less, and read less

A shop's row in Identity holds public fields (name, description) **and** private ones (contact name, phone, street, bank
account). The public shop page needs only the first kind, and the city. Anyone can call it, without signing in:

```http
GET /v1/shops/0193a1b2-0000-7000-8000-0000000000bb HTTP/1.1
Host: localhost:5080
```

```http
HTTP/1.1 200 OK
Content-Type: application/json

{
  "shopId": "0193a1b2-0000-7000-8000-0000000000bb",
  "name": "Tiệm Bánh An",
  "description": "Bánh mì mỗi sáng",
  "sellerType": "individual",
  "province": { "code": "79", "name": { "vi": "TP Hồ Chí Minh", "en": "Ho Chi Minh City" } },
  "joinedAt": "2026-11-24T03:00:00Z"
}
```

| Field of the row | Sent? | Why |
| :-- | :-- | :-- |
| name, description, seller type | yes | The page exists to show who the seller is |
| province code of the pickup address | yes | Buyers want to know where the shop is; a city does not locate a person |
| `created_at` | yes, as `joinedAt` | "Joined November 2026" |
| contact name, phone, district, ward, street | **no** | Enough to find a person's home |
| bank name, account number, holder | **no** | Only payouts need them |

Two ways to build that answer:

1. **Load the whole row, then copy the public fields into a response object.** It works, but the phone and the bank account
   are now in memory, and one careless change ("just return the entity") sends them out.
2. **Ask the database for the public columns only.** The private columns are never read, so no later change in the
   response code can leak them. HiveSpace does this. The query is roughly:

```sql
SELECT id, name, description, seller_type, pickup_province_code, created_at
FROM shops
WHERE id = $1
LIMIT 1;
```

The answer is also **the same for everyone**, the shop's own seller included. There is no "if the caller is the owner, add
the phone" branch, so a bug in that check cannot exist.

## Worked example

What an attacker learns from each HiveSpace table if **only that table** leaks:

| Table | Holds | The thief learns | Kept for |
| :-- | :-- | :-- | :-- |
| `audit_entries` | user id, type, method, reason, time | That some unknown id signed in | 90 days |
| `sign_in_code_challenges` | email hash, code hash, times | Can test whether a **known** address asked for a code | 1 day after expiry |
| `external_logins` | provider, `sub`, user id | A number that means little outside Google | as long as the link |
| `users` | email, name, optional phone, gender, birthday | The real damage | as long as the account |

Row two is a pseudonym, not anonymity: emails can be guessed, hashed and compared. That is why it is also deleted quickly.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Encryption solves it | It helps when a disk is stolen, not when the app or an employee reads the data. |
| A hashed email is anonymous | Anyone with a list of emails can hash and compare. |
| Logs do not count | Logs are often the least protected copy. |
| More data is always useful later | Unused data has a cost and a risk every day. |
| It is a job for lawyers | Most of it is decided by the fields in your tables and events. |

## Try it yourself

1. Open [AuditEntry.cs](../../../services/identity/src/Identity.Domain/Auditing/AuditEntry.cs) and list what a security
   team might miss. Is it worth storing?
2. Pick any event in `contracts/events/`. For each field name one consumer that uses it.
3. Register a user, sign in, then search the service logs for the email address.

# Part 2 — Reference and interview

## Variants and when to use each

| Technique | Use when | Avoid when |
| :-- | :-- | :-- |
| Do not collect | No feature needs it | A law requires the record |
| Hash for look-up | You only need "is it the same?" | You must show the value again |
| HMAC with a secret key | Values are guessable (emails, phones) | You cannot manage a key |
| Last digits only | Showing a bank account or card | |
| Short retention | Codes, logs, sessions | Audit or tax rules ask for longer |
| Aggregates | Statistics | Support cases |
| Column projection into a public view type | A public or less-trusted reader sees a subset of a row | The caller really needs the whole object |
| Coarser value (city instead of street) | Location helps the reader, the exact address does not | The reader must deliver or visit |

## Security and pitfalls

- **Copies you forget**: queues, dead letters, backups, exports, test databases, error trackers.
- **Request-body logging.** One debug line can undo everything.
- **Deletion that depends on one service.** Every consumer with a copy must delete too.
- **Returning the entity.** Serialising the database object sends every field, today's and tomorrow's. OWASP calls the result
  *Broken Object Property Level Authorization* (API3:2023). Defence: a separate response type, a closed schema
  (`additionalProperties: false`) and a test that the body has **exactly** the expected keys.
- **Hiding in the client.** Sending the phone and not showing it in the UI is still a leak; anyone can read the response.
- **"Owner sees more" branches** on a public endpoint. Give the owner a separate endpoint instead (`/v1/shops/me`).
- **Cutting too deep.** Without an IP in the audit log, investigating an attack is harder. Decide, and write down why.

## Compared with neighbours

| | Minimisation | Encryption | Access control |
| :-- | :-- | :-- | :-- |
| Question | Do we need it? | Is it readable when stolen? | Who may read it? |
| Protects against | Every leak | Lost disks and backups | Curious or wrong users |

| | Pseudonymised | Anonymised |
| :-- | :-- | :-- |
| Can be linked back | Yes, with extra data | No |
| Still personal data | Yes | No |

| Way to keep private fields out of a response | Private data read from the database? | What can still go wrong |
| :-- | :-- | :-- |
| Projection into a public type (HiveSpace) | No | Someone adds a column to the projection; the key-set test catches it |
| Load entity, map to a DTO | Yes | A new mapping line, or returning the entity by mistake |
| Serialiser ignore attributes on the entity | Yes | One forgotten attribute on a new field |
| Filter in the UI only | Yes, and sent | Everything: it is not a defence |

## Applied in HiveSpace

**The rule.** NFR-LEG-001 lists the only fields the system may collect. Dev-standards §5 forbids logging passwords, tokens,
full bank numbers, email bodies or full personal data.

- **FEAT-002.** Phone, gender and birthday never leave Identity. The comment and the closed schema say so
  ([v1.schema.json](../../../contracts/events/UserProfileChanged/v1.schema.json)). A change of only the phone sends no
  event.
- **FEAT-004.** Four claims survive
  ([ExternalLoginSetup.cs:110-124](../../../services/identity/src/Identity.Api/External/ExternalLoginSetup.cs#L110)),
  Google's tokens are not stored, and failures log only provider, code and exception type.
- **FEAT-005.** Audit rows have no email, IP or user agent, and a sweeper deletes them after 90 days
  ([AuditRetentionSweeper.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/AuditRetentionSweeper.cs)).
- **FEAT-006.** The challenge keeps only the email hash and is purged a day after expiry
  ([SignInChallengeSweeper.cs](../../../services/identity/src/Identity.Infrastructure/Persistence/SignInChallengeSweeper.cs)).

- **FEAT-011.** The public shop page reads only the public columns
  ([EfPublicShopReadStore.cs:9-15](../../../services/identity/src/Identity.Infrastructure/Persistence/EfPublicShopReadStore.cs))
  into `PublicShopView`, whose OpenAPI schema is closed. Of the private pickup address, only the province code goes out, and
  never in an event (TAC-011-1). The answer is the same for the owner and for a visitor; the contract scenario in
  [public-shop.feature](../../../contracts/features/identity/public-shop.feature) checks the exact key set and that no saved
  contact, address or payout value appears, with and without the owner's token.

**Open points.** Account deletion and data export are undecided (OQ-18). And the plain email **does** travel in some events,
because Notification must send to it.

## Interview questions

1. **What is data minimisation, and how does it show in your code?**
   <details><summary>Answer</summary>

   Collect, share, store and log only what a purpose needs, for as long as it needs it. In HiveSpace: closed event schemas
   without phone or birthday, four of Google's claims, hashed emails for sign-in codes, audit rows without IP, and sweepers
   for retention.
   </details>

2. **Is a SHA-256 of an email anonymous?**
   <details><summary>Answer</summary>

   No, it is a **pseudonym**. Emails are guessable: hash a list and compare. It removes the casual exposure and keeps
   look-ups possible. An HMAC with a secret key is stronger, and short retention limits the rest.
   </details>

3. **Security wants IP addresses in the audit log. Privacy does not. Decide.**
   <details><summary>Answer</summary>

   Start with the purpose. If IPs are needed to detect attacks, keep them in a **separate, short-lived** place with few
   readers, for example gateway logs for days instead of audit rows for months. HiveSpace left them out and accepts weaker
   investigation; a correlation id links to the technical logs while those exist.
   </details>

4. **How do you stop the next developer from adding the phone to an event?**
   <details><summary>Answer</summary>

   Make it fail: `additionalProperties: false` in the schema, checked by producer tests. The change then needs an edit of
   the contract, which is visible in review. A comment states the reason.
   </details>

5. **A public endpoint shows part of a row that also holds private data. How do you build it so it cannot leak?**
   <details><summary>Answer</summary>

   **Project** only the public columns into a **dedicated response type**, so the private ones are never read; close the
   schema (`additionalProperties: false`); give the owner a **separate** endpoint instead of an owner branch; and test
   that the body has exactly the expected keys and contains none of the saved private values, also when the owner calls it.
   HiveSpace's public shop endpoint does all four (FEAT-011).
   </details>

6. **What is OWASP API3:2023, and how is it different from IDOR?**
   <details><summary>Answer</summary>

   *Broken Object Property Level Authorization*: the caller may see the **object** but not every **property** of it
   (excessive data exposure), or may change properties they should not (mass assignment). IDOR / BOLA (API1) is about
   reaching an object you should not reach at all. The public shop is a property-level case: anyone may see the shop, no one
   may see its phone.
   </details>

## References

- [GDPR Article 5](https://gdpr-info.eu/art-5-gdpr/) — the principles: purpose limitation, minimisation, storage limitation.
- [OWASP Logging Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Logging_Cheat_Sheet.html) — its list of data to keep out of logs.
- [OWASP API Security Top 10 2023 — API3 Broken Object Property Level Authorization](https://owasp.org/API-Security/editions/2023/en/0xa3-broken-object-property-level-authorization/) — excessive data exposure and how to prevent it.
- [OWASP User Privacy Protection Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/User_Privacy_Protection_Cheat_Sheet.html) — technical measures.
