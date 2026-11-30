import { flushPromises, mount } from '@vue/test-utils'
import { describe, expect, it } from 'vitest'
import { defineComponent, h } from 'vue'

import Combobox, { type ComboboxEntry } from '../Combobox.vue'
import ConfirmModal from '../ConfirmModal.vue'
import ModalHost from '../ModalHost.vue'
import MoneyInput from '../MoneyInput.vue'
import { useModal } from '../useModal'
import VariantMatrix from '../VariantMatrix.vue'

// FEAT-012 T12: the design.md components built for the product editor (Combobox §4.2, Money input §4.2, Modal §4.3, VariantMatrix §4.8).

const comboStrings = { noMatchesText: 'No matches', useTextLabel: 'Use "{text}"', removeLabel: 'Remove {value}' }
const brands = [
  { value: 1, label: 'Samsung' },
  { value: 2, label: 'Đồng Tâm' },
  { value: 3, label: 'Apple' },
]

function mountCombo(props: Record<string, unknown>) {
  let model: ComboboxEntry[] = (props.modelValue as ComboboxEntry[]) ?? []
  const wrapper = mount(Combobox, {
    attachTo: document.body,
    props: { options: brands, ...comboStrings, ...props, modelValue: model, 'onUpdate:modelValue': (v: ComboboxEntry[]) => { model = v; void wrapper.setProps({ modelValue: v }) } },
  })
  return { wrapper, model: () => model }
}

describe('Combobox', () => {
  it('filters ignoring case and accents', async () => {
    const { wrapper } = mountCombo({})
    await wrapper.get('input').setValue('dong tam')

    const options = wrapper.findAll('[role=option]').map((o) => o.text())
    expect(options).toEqual(['Đồng Tâm'])
  })

  it('single: choosing an option sets it and closes the list', async () => {
    const { wrapper, model } = mountCombo({})
    await wrapper.get('input').trigger('focus')
    await wrapper.findAll('[role=option]')[2]!.trigger('mousedown')

    expect(model()).toEqual([{ value: 3 }])
    expect(wrapper.get('input').attributes('aria-expanded')).toBe('false')
  })

  it('multiple: chips up to the maximum, then the other options are disabled; Backspace removes the last chip', async () => {
    const { wrapper, model } = mountCombo({ multiple: true, max: 2 })
    await wrapper.get('input').trigger('focus')
    await wrapper.findAll('[role=option]')[0]!.trigger('mousedown')
    await wrapper.findAll('[role=option]')[1]!.trigger('mousedown')

    expect(model()).toEqual([{ value: 1 }, { value: 2 }])
    expect(wrapper.findAll('[data-testid=combobox-chip]')).toHaveLength(2)
    expect(wrapper.findAll('[role=option]')[2]!.attributes('aria-disabled')).toBe('true')

    await wrapper.get('input').trigger('keydown', { key: 'Backspace' })
    expect(model()).toEqual([{ value: 1 }])
  })

  it('offers the own-text item only when the typed text matches no option ignoring case', async () => {
    const { wrapper, model } = mountCombo({ multiple: true, max: 5, allowsCustom: true })
    await wrapper.get('input').setValue('samsung')
    expect(wrapper.text()).not.toContain('Use "')

    await wrapper.get('input').setValue('  Hãng   Nhỏ ')
    expect(wrapper.text()).toContain('Use "Hãng Nhỏ"')
    await wrapper.get('input').trigger('keydown', { key: 'ArrowUp' })
    await wrapper.get('input').trigger('keydown', { key: 'Enter' })

    expect(model()).toEqual([{ text: 'Hãng Nhỏ' }])
  })

  it('says when nothing matches', async () => {
    const { wrapper } = mountCombo({})
    await wrapper.get('input').setValue('zzz')

    expect(wrapper.text()).toContain('No matches')
  })

  it('follows the combobox pattern', () => {
    const { wrapper } = mountCombo({ label: 'Brand' })
    const input = wrapper.get('input')

    expect(input.attributes('role')).toBe('combobox')
    expect(input.attributes('aria-controls')).toBe(wrapper.get('[role=listbox]').attributes('id'))
  })

  it('reads as searchable: the search placeholder when empty, the chosen value as placeholder while open', async () => {
    const { wrapper } = mountCombo({ searchPlaceholder: 'Search or choose…' })
    expect(wrapper.get('input').attributes('placeholder')).toBe('Search or choose…')

    await wrapper.setProps({ modelValue: [{ value: 3 }] })
    await wrapper.get('input').trigger('focus')
    expect((wrapper.get('input').element as HTMLInputElement).value).toBe('')
    expect(wrapper.get('input').attributes('placeholder')).toBe('Apple')
  })

  it('single: the labelled clear button empties the value; none without a value or in multiple mode', async () => {
    const { wrapper, model } = mountCombo({ modelValue: [{ value: 1 }], clearLabel: 'Clear {value}' })
    const clear = wrapper.get('[data-testid=combobox-clear]')
    expect(clear.attributes('aria-label')).toBe('Clear Samsung')

    await clear.trigger('click')
    expect(model()).toEqual([])
    expect(wrapper.get('input').attributes('aria-expanded')).toBe('false')
    expect(wrapper.find('[data-testid=combobox-clear]').exists()).toBe(false)

    const multiple = mountCombo({ multiple: true, max: 3, modelValue: [{ value: 1 }] })
    expect(multiple.wrapper.find('[data-testid=combobox-clear]').exists()).toBe(false)
  })

  it('single: choosing the checked option again, or Backspace in the empty input, clears it', async () => {
    const { wrapper, model } = mountCombo({ modelValue: [{ value: 3 }] })
    await wrapper.get('input').trigger('focus')
    await wrapper.findAll('[role=option]')[2]!.trigger('mousedown')
    expect(model()).toEqual([])

    await wrapper.setProps({ modelValue: [{ value: 2 }] })
    await wrapper.get('input').trigger('focus')
    await wrapper.get('input').trigger('keydown', { key: 'Backspace' })
    expect(model()).toEqual([])
  })
})

describe('MoneyInput', () => {
  it.each([
    ['vi', '150.000'],
    ['en', '150,000'],
  ] as const)('shows %s thousands separators and the dong suffix', (locale, shown) => {
    const wrapper = mount(MoneyInput, { props: { modelValue: 150000, locale } })

    expect((wrapper.get('input').element as HTMLInputElement).value).toBe(shown)
    expect(wrapper.text()).toContain('₫')
  })

  it('accepts digits only and emits whole dong', async () => {
    const wrapper = mount(MoneyInput, { props: { modelValue: null } })
    await wrapper.get('input').setValue('1a5.0,0')

    expect(wrapper.emitted('update:modelValue')!.at(-1)).toEqual([1500])
    await wrapper.get('input').setValue('')
    expect(wrapper.emitted('update:modelValue')!.at(-1)).toEqual([null])
  })
})

describe('useModal with ConfirmModal', () => {
  it('resolves true on confirm and false on keep', async () => {
    let answer: Promise<boolean | undefined> | undefined
    const Opener = defineComponent({
      setup() {
        const { openModal } = useModal()
        return () => h('button', { onClick: () => { answer = openModal<boolean>(ConfirmModal, { title: 'Leave?', body: 'Lost.', confirmLabel: 'Leave', cancelLabel: 'Stay' }) } }, 'open')
      },
    })
    const host = mount({ render: () => [h(Opener), h(ModalHost)] }, { attachTo: document.body })

    await host.get('button').trigger('click')
    await flushPromises()
    expect(host.get('dialog').text()).toContain('Lost.')
    await host.get('[data-testid=confirm-ok]').trigger('click')
    expect(await answer).toBe(true)
    await flushPromises()
    expect(host.find('dialog').exists()).toBe(false)

    await host.get('button').trigger('click')
    await flushPromises()
    await host.get('[data-testid=confirm-cancel]').trigger('click')
    expect(await answer).toBe(false)
    host.unmount()
  })
})

describe('VariantMatrix', () => {
  const labels = { setForAll: 'Set for all', apply: 'Apply', price: 'Price (₫)', stock: 'Stock', priceCell: '{combination} price', stockCell: '{combination} stock' }
  const rows = [
    { combination: ['Đỏ', 'M'], price: 150000, stock: '25' },
    { combination: ['Đỏ', 'L'], price: null, stock: '', stockError: 'Stock must be a whole number.' },
  ]

  it('renders one row per combination with named cells and the row error', () => {
    const wrapper = mount(VariantMatrix, { props: { optionNames: ['Màu', 'Size'], rows, labels, locale: 'vi' } })

    expect(wrapper.findAll('[data-testid=variant-row]')).toHaveLength(2)
    expect(wrapper.find('[aria-label="Đỏ / L stock"]').attributes('aria-invalid')).toBe('true')
    expect(wrapper.get('[data-testid=row-error]').text()).toBe('Stock must be a whole number.')
  })

  it('Apply emits the bulk values and clears them', async () => {
    const wrapper = mount(VariantMatrix, { props: { optionNames: ['Màu', 'Size'], rows, labels, locale: 'vi' } })
    await wrapper.get('[data-testid=bulk-price] input, input[aria-label="Set for all: Price (₫)"]').setValue('99000')
    await wrapper.get('[data-testid=bulk-stock]').setValue('7')
    await wrapper.get('[data-testid=bulk-apply]').trigger('click')

    expect(wrapper.emitted('apply')).toEqual([[99000, '7']])
    expect((wrapper.get('[data-testid=bulk-stock]').element as HTMLInputElement).value).toBe('')
  })
})
