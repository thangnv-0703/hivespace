// Pure rules of the product page's option choice (FR-CAT-013, FR-CAT-014, FEAT-015 §5.4). A choice has one entry per
// option, `null` while that option is unchosen.

export interface SelectableVariant {
  variantId: string
  optionValues: string[]
}

export type Choice = (string | null)[]
export type AvailabilityState = 'in_stock' | 'low_stock' | 'sold_out' | 'unknown'

/** Nothing is preselected (BR-015-5). */
export const emptyChoice = (optionCount: number): Choice => Array<string | null>(optionCount).fill(null)

/** Pressing the chosen value again clears it. */
export const toggle = (choice: Choice, option: number, value: string): Choice =>
  choice.map((current, index) => (index !== option ? current : current === value ? null : value))

const matches = (variant: SelectableVariant, choice: Choice, skip = -1) =>
  choice.every((value, index) => index === skip || value === null || variant.optionValues[index] === value)

/** The variant once every option is chosen; a product without options has its one variant from the start. */
export function chosenVariant<V extends SelectableVariant>(variants: V[], choice: Choice): V | undefined {
  return choice.includes(null) ? undefined : variants.find((variant) => matches(variant, choice))
}

/**
 * Per option, the values to mark as sold out: every variant with that value and the current choices of the other options
 * is `sold_out`. An unknown or missing state never marks (BR-015-6, BR-015-7).
 */
export function soldOutValues(
  options: { values: string[] }[],
  variants: SelectableVariant[],
  choice: Choice,
  states: ReadonlyMap<string, AvailabilityState>,
): Set<string>[] {
  return options.map((option, index) => {
    const marked = option.values.filter((value) => {
      const candidates = variants.filter((v) => v.optionValues[index] === value && matches(v, choice, index))
      return candidates.length > 0 && candidates.every((v) => states.get(v.variantId) === 'sold_out')
    })
    return new Set(marked)
  })
}

export function allSoldOut(variants: SelectableVariant[], states: ReadonlyMap<string, AvailabilityState>): boolean {
  return variants.length > 0 && variants.every((v) => states.get(v.variantId) === 'sold_out')
}
