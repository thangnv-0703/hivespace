import { describe, expect, it } from 'vitest'
import { detectLocale, formatMoney, monthAndYear } from './index'

describe('formatMoney (FR-CUR-002)', () => {
  it('formats VND in Vietnamese as whole dong', () => {
    expect(formatMoney({ amount: 300000, currency: 'VND' }, 'vi').replace(/\s/g, ' ')).toBe('300.000 ₫')
  })

  it('formats VND in English', () => {
    expect(formatMoney({ amount: 300000, currency: 'VND' }, 'en')).toBe('₫300,000')
  })

  it('rejects a currency that is not enabled', () => {
    expect(() => formatMoney({ amount: 1, currency: 'USD' }, 'en')).toThrow()
  })
})

describe('detectLocale (FR-LOC-003)', () => {
  it.each([
    [null, ['en-US'], 'en'],
    [null, ['vi-VN'], 'vi'],
    [null, ['fr-FR'], 'vi'],
    ['vi', ['en-US'], 'vi'],
  ] as const)('saved=%s browser=%s → %s', (saved, langs, want) => {
    expect(detectLocale(saved, langs)).toBe(want)
  })
})

describe('monthAndYear (AC-011-1.2)', () => {
  it('gives a number in Vietnamese and the name in English', () => {
    expect(monthAndYear('2026-11-15T00:00:00Z', 'vi')).toEqual({ month: '11', year: '2026' })
    expect(monthAndYear('2026-11-15T00:00:00Z', 'en')).toEqual({ month: 'November', year: '2026' })
  })

  it('counts the month in Vietnam time: 18:00 UTC on 30 November is already December', () => {
    expect(monthAndYear('2026-11-30T18:00:00Z', 'vi')).toEqual({ month: '12', year: '2026' })
    expect(monthAndYear('2026-11-30T18:00:00Z', 'en')).toEqual({ month: 'December', year: '2026' })
  })
})
