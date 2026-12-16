/** UTC everywhere; Asia/Ho_Chi_Minh only at the UI edge (NFR-L10N-002). */
export const DISPLAY_TIME_ZONE = 'Asia/Ho_Chi_Minh'

export function formatDateTime(isoUtc: string, locale: string): string {
  return new Intl.DateTimeFormat(locale === 'vi' ? 'vi-VN' : 'en-GB', {
    dateStyle: 'medium',
    timeStyle: 'short',
    timeZone: DISPLAY_TIME_ZONE,
  }).format(new Date(isoUtc))
}

/**
 * The month and year of an instant in Vietnam time, as the pieces of "Joined {month} {year}" (FEAT-011 AC-011-1.2):
 * a number in Vietnamese, the month's name in English. `Intl`'s own Vietnamese text is a different sentence, so the
 * sentence stays an i18n message.
 */
export function monthAndYear(isoUtc: string, locale: string): { month: string; year: string } {
  const parts = new Intl.DateTimeFormat(locale === 'vi' ? 'vi-VN' : 'en-GB', {
    month: locale === 'vi' ? 'numeric' : 'long',
    year: 'numeric',
    timeZone: DISPLAY_TIME_ZONE,
  }).formatToParts(new Date(isoUtc))
  const pick = (type: string) => parts.find((part) => part.type === type)?.value ?? ''
  return { month: pick('month'), year: pick('year') }
}
