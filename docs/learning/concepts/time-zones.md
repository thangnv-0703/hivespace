# Time zones

> Related: [i18n](i18n.md) · [value-objects](value-objects.md) · [test-doubles](test-doubles.md)
> Applied in: [FEAT-002](../features/FEAT-002-profile-and-language.md), [FEAT-003](../features/FEAT-003-change-password.md)
> New to this? Read Part 1 top to bottom. Preparing for an interview? Jump to [Part 2](#part-2--reference-and-interview).

# Part 1 — Learn it from scratch

## In one sentence

A moment in time is the same everywhere, but the **clock and the calendar date** people read for it depend on where they
are, so a program must always know which of the two it means.

## Words you need first

| Word | What it means |
| :-- | :-- |
| **Instant** | One exact moment, the same for the whole world. |
| **UTC** | The world's reference clock. Instants are written in it: `2026-11-19T18:00:00Z`. |
| **Offset** | The distance from UTC: `+07:00`. |
| **Time zone** | A place with its **rules** for offsets over the years: `Asia/Ho_Chi_Minh`. |
| **Daylight saving time (DST)** | Some zones move the clock twice a year. |
| **Calendar date** | `1998-04-12`: a day, with no time and no zone. |

## The story: life without it

It is 01:00 on 20 November in Hanoi. Linh's baby was born an hour ago and she types the date of birth: 20 November.

The server runs in the cloud, in UTC, where it is still 18:00 on **19** November. It answers: "The date of birth is in the
future."

The same week, An gets an email: "Your password was changed at 10:42." She was asleep at 10:42. It was 17:42 in Vietnam;
the email showed UTC.

What we want instead: one way to store moments, and a conscious choice of zone whenever a person sees a time or a rule
uses the word "today".

## The idea in plain words

A live football match starts once. Newspapers in Hanoi and London print different times for it, and both are right.

| Match | Software |
| :-- | :-- |
| The kick-off itself | An instant, stored in UTC |
| The time printed in each newspaper | The instant shown in a time zone |
| "The final is on 14 July" | A calendar date |
| The newspaper's city | The user's or the business's zone |

Dates of birth belong to the third row. A birthday does not move when you fly to London.

## Step by step, with real messages

### 1. Store and send UTC

```json
{"type":"PasswordChanged","data":{"changedAt":"2026-11-23T10:42:05Z"}}
```

| Part | Meaning |
| :-- | :-- |
| `T` | Separates date and time (ISO 8601) |
| `Z` | UTC. Without it the reader has to guess |

### 2. Convert at the last moment, for a person

The email service turns it into Vietnam time when it writes the text:

```python
changed_at.astimezone(VIETNAM).strftime("%H:%M %d/%m/%Y")   # 17:42 23/11/2026
```

The web app does the same with an explicit zone:

```ts
new Intl.DateTimeFormat('vi-VN', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh' })
```

### 3. Choose the zone for "today"

```csharp
public static DateOnly TodayInVietnam(DateTimeOffset utcNow) =>
    DateOnly.FromDateTime(utcNow.ToOffset(TimeSpan.FromHours(7)).DateTime);
```

### 4. Keep a birthday a date

`"dateOfBirth":"1998-04-12"` is read into a `DateOnly` and stored in a `date` column. No time, no zone, no conversion.

## Worked example

Computed with Python's `zoneinfo`:

| Instant (UTC) | In Vietnam | In New York |
| :-- | :-- | :-- |
| `2026-11-19T16:59:59Z` | 23:59:59, **19** Nov | 11:59:59, 19 Nov |
| `2026-11-19T17:00:00Z` | 00:00:00, **20** Nov | 12:00:00, 19 Nov |
| `2026-11-19T18:00:00Z` (Linh) | 01:00, **20** Nov | 13:00, 19 Nov |

So from 17:00 UTC until midnight UTC, seven hours each day, Vietnam is already on the next date.

Why a zone is more than an offset:

| Instant | New York | Vietnam |
| :-- | :-- | :-- |
| `2026-07-01T12:00Z` | 08:00 (`-04:00`) | 19:00 (`+07:00`) |
| `2026-12-01T12:00Z` | 07:00 (`-05:00`) | 19:00 (`+07:00`) |

And the classic birthday bug, in JavaScript: `new Date("2000-03-05")` means midnight **UTC**. Shown in New York it prints
**4 Mar 2000**.

## Common misconceptions

| Myth | Reality |
| :-- | :-- |
| Store everything in UTC and you are done | Right for past moments. Birthdays are dates, and future local events need the zone. |
| `+07:00` is a time zone | It is an offset. Zones have rules and a history. |
| Postgres `timestamptz` stores the zone | It converts to UTC and stores only the instant. |
| Vietnam has no DST, so nothing can go wrong | The server, the browser and the test machine are often elsewhere. |
| The browser's zone is the user's home zone | It is where the device thinks it is. |

## Try it yourself

1. In the Console: `new Intl.DateTimeFormat('en-GB', { dateStyle: 'medium', timeZone: 'America/New_York' }).format(new Date('2000-03-05'))`.
   Predict the answer first.
2. Read the test `Today_for_the_date_rule_is_the_date_in_Vietnam` in
   [ProfileFlowTests.cs:111](../../../services/identity/tests/Identity.IntegrationTests/ProfileFlowTests.cs#L111). What
   would happen if the rule used UTC?
3. Change your system clock's zone and reload an order page. Which times move?

# Part 2 — Reference and interview

## Variants and when to use each

| What you have | Store | .NET type | Postgres |
| :-- | :-- | :-- | :-- |
| Something that happened | UTC instant | `DateTimeOffset` | `timestamptz` |
| A birthday, a due date | Date only | `DateOnly` | `date` |
| A future local event ("9:00 on 1 March in Hanoi") | Local time **and** zone name | `DateTime` + zone id | `timestamp` + `text` |
| A daily opening hour | Time only, zone of the shop | `TimeOnly` | `time` |

## Security and pitfalls

- **`DateTime.Now`.** Its value depends on the server. Use an injected clock and UTC.
- **Grouping by day** in UTC counts everything sold in Vietnam between 00:00 and 07:00 as the day before. Group by the
  business's local date.
- **DST gaps.** In some zones 02:30 does not exist one night a year, and 01:30 happens twice on another.
- **Missing time-zone data.** Small containers may lack it. Test that the zone loads.
- **Comparing precision.** A database may keep fewer digits than your language; an "equal" check then fails. FEAT-003
  uses whole milliseconds for this reason.

## Compared with neighbours

| | Offset (`+07:00`) | Zone (`Asia/Ho_Chi_Minh`) |
| :-- | :-- | :-- |
| Tells you the past instant | Yes | Yes |
| Right for future dates | No, rules can change | Yes |
| Knows DST | No | Yes |

| | Time zone | Locale |
| :-- | :-- | :-- |
| Decides | Which clock | How it is written (`23/11/2026` or `11/23/2026`) |
| HiveSpace | Always Vietnam | The user's language |

## Applied in HiveSpace

**The rule** (NFR-L10N-002, dev-standards §5): store UTC, send ISO 8601 with `Z`, convert to `Asia/Ho_Chi_Minh` only at the
edge. The web helper is [time.ts](../../../web/packages/core/src/time.ts).

**FEAT-002.** "Not in the future" uses Vietnam's date
([ProfileView.cs:37](../../../services/identity/src/Identity.Application/Features/Profile/ProfileView.cs#L37)). The
handler passes `today` into [DateOfBirth.cs](../../../services/identity/src/Identity.Domain/Users/DateOfBirth.cs), so the
domain stays free of clocks and the test can set 18:00 UTC.

**FEAT-003.** `PasswordChanged` carries UTC, and the email prints Vietnam time through `ZoneInfo`
([service.py](../../../services/notification/src/notification/features/emails/service.py)).

**Two ways, both correct.** Identity uses a fixed `+7` and Notification the named zone. Vietnam has had `+07:00` without DST
since 1975, so "today" gives the same answer. The fixed offset would be wrong the day HiveSpace serves another country.

## Interview questions

1. **How do you store dates and times?**
   <details><summary>Answer</summary>

   By meaning. **Past events**: a UTC instant. **Birthdays and due dates**: a plain date. **Future local events**: local time
   plus the zone name, because the rules can change. Convert for display only, at the edge.
   </details>

2. **"Date of birth not in the future": why does a zone matter?**
   <details><summary>Answer</summary>

   "Today" is different in each zone. Between 17:00 and 24:00 UTC Vietnam is already on the next day, so a UTC check would
   reject a valid date for seven hours each day. Use the zone of the user or the business, and write down which.
   </details>

3. **What does `timestamptz` store?**
   <details><summary>Answer</summary>

   An instant, internally in UTC. The zone in the input is used to convert and then **forgotten**. On output it is shown in
   the session's zone. If the original zone matters, store its name in another column.
   </details>

4. **How do you test time rules?**
   <details><summary>Answer</summary>

   Inject the clock (`TimeProvider` in .NET), set it to a chosen instant in the test, and pass "today" into the domain.
   Choose the edges: one second before and after local midnight.
   </details>

5. **You add sellers in another country. What breaks?**
   <details><summary>Answer</summary>

   Every place that assumes Vietnam: the `+7` in `TodayInVietnam`, the display zone constant, daily reports. Stored data is
   fine because it is UTC. You would add a zone per user or shop and pass it to those functions.
   </details>

## References

- [MDN: Intl.DateTimeFormat](https://developer.mozilla.org/en-US/docs/Web/JavaScript/Reference/Global_Objects/Intl/DateTimeFormat) — showing an instant in a zone.
- [RFC 3339](https://www.rfc-editor.org/rfc/rfc3339) — the timestamp format used in APIs.
- [PostgreSQL: date/time types](https://www.postgresql.org/docs/17/datatype-datetime.html) — what `timestamptz` really keeps.
- [.NET: choose between date and time types](https://learn.microsoft.com/dotnet/standard/datetime/choosing-between-datetime) — which type for which meaning.
- [IANA Time Zone Database](https://www.iana.org/time-zones) — where the rules come from.
