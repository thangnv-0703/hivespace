import { describe, expect, it } from 'vitest'

import {
  allSoldOut,
  chosenVariant,
  emptyChoice,
  soldOutValues,
  toggle,
  type AvailabilityState,
} from '../features/catalog/variantSelection'

const options = [{ values: ['Đỏ', 'Xanh'] }, { values: ['M', 'L'] }]
const variant = (variantId: string, ...optionValues: string[]) => ({ variantId, optionValues })
const variants = [variant('rm', 'Đỏ', 'M'), variant('rl', 'Đỏ', 'L'), variant('xm', 'Xanh', 'M'), variant('xl', 'Xanh', 'L')]
const states = (entries: Record<string, AvailabilityState>) => new Map(Object.entries(entries))
const marks = (choice: (string | null)[], of: Record<string, AvailabilityState>) =>
  soldOutValues(options, variants, choice, states(of)).map((set) => [...set])

describe('variant selection', () => {
  it('AC-015-2.1: starts with nothing chosen and no variant', () => {
    expect(emptyChoice(2)).toEqual([null, null])
    expect(chosenVariant(variants, emptyChoice(2))).toBeUndefined()
  })

  it('AC-015-2.2: a partial choice determines no variant', () => {
    expect(chosenVariant(variants, ['Đỏ', null])).toBeUndefined()
  })

  it('AC-015-2.3: a full choice determines the variant, and changing a value changes it', () => {
    const choice = toggle(toggle(emptyChoice(2), 0, 'Đỏ'), 1, 'M')
    expect(chosenVariant(variants, choice)?.variantId).toBe('rm')
    expect(chosenVariant(variants, toggle(choice, 0, 'Xanh'))?.variantId).toBe('xm')
  })

  it('clears an option when its chosen value is pressed again', () => {
    expect(toggle(['Đỏ', 'M'], 1, 'M')).toEqual(['Đỏ', null])
  })

  it('AC-015-2.4: a product without options has its variant at once', () => {
    expect(chosenVariant([variant('only')], emptyChoice(0))?.variantId).toBe('only')
  })

  it('AC-015-2.8: marks follow the choice made in the other option', () => {
    const of: Record<string, AvailabilityState> = { rm: 'sold_out', rl: 'in_stock', xm: 'in_stock', xl: 'sold_out' }
    expect(marks([null, null], of)).toEqual([[], []])
    expect(marks(['Đỏ', null], of)).toEqual([[], ['M']])
    expect(marks([null, 'L'], of)).toEqual([['Xanh'], []])
    // The marked value can still be chosen, and then determines its variant.
    expect(chosenVariant(variants, toggle(['Đỏ', null], 1, 'M'))?.variantId).toBe('rm')
  })

  it('marks a value whose every variant is sold out, and never for an unknown one', () => {
    expect(marks([null, null], { rm: 'sold_out', rl: 'sold_out' })).toEqual([['Đỏ'], []])
    expect(marks([null, null], { rm: 'sold_out', rl: 'unknown' })).toEqual([[], []])
  })

  it('says the product is sold out only when every variant is', () => {
    expect(allSoldOut(variants, states({ rm: 'sold_out', rl: 'sold_out', xm: 'sold_out', xl: 'sold_out' }))).toBe(true)
    expect(allSoldOut(variants, states({ rm: 'sold_out', rl: 'sold_out', xm: 'sold_out' }))).toBe(false)
    expect(allSoldOut(variants, states({}))).toBe(false)
  })
})
