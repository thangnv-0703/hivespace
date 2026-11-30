<script setup lang="ts">
// SCR-SEL-004 create mode (FEAT-012; ui-design SCR-SEL-004, technical-design §5.11). One request creates the whole product; the
// form keeps nothing server-side before publish (BR-012-1, BR-012-13). Client checks mirror §3.2; server messages win.
import { formatMoney } from '@hivespace/core'
import {
  Alert,
  Button,
  Card,
  Combobox,
  ConfirmModal,
  Input,
  MoneyInput,
  PageHeader,
  Skeleton,
  TextArea,
  VariantMatrix,
  useModal,
  type ComboboxEntry,
} from '@hivespace/ui'
import { ChevronRight, CircleCheck, Plus, Trash2, X } from '@lucide/vue'
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { onBeforeRouteLeave, useRouter } from 'vue-router'

import {
  loadCategory,
  loadShopSetup,
  publishProduct,
  type CategoryDetail,
  type CategoryItem,
  type FieldProblem,
  type ProductCreated,
} from './api'
import CategoryPicker from './CategoryPicker.vue'
import {
  LIMITS,
  checkForm,
  codePoints,
  distinctValues,
  gridSize,
  rebuildGrid,
  toRequest,
  type ProductForm,
} from './model'
import { useProductsSession } from './sessionPort'

const { t, locale } = useI18n()
const router = useRouter()
const session = useProductsSession()
const { openModal } = useModal()

const lang = computed(() => (locale.value === 'en' ? 'en' : 'vi') as 'vi' | 'en')
const nameOf = (item: { name: { vi: string; en: string } }) =>
  lang.value === 'en' ? item.name.en : item.name.vi
const number = (n: number) =>
  new Intl.NumberFormat(lang.value === 'en' ? 'en-US' : 'vi-VN').format(n)
const money = (amount: number) => formatMoney({ amount, currency: 'VND' }, lang.value)

const blank = (): ProductForm => ({
  categoryId: null,
  title: '',
  description: '',
  attributes: {},
  options: [],
  single: { price: null, stock: '' },
  variants: [],
})
const form = reactive<ProductForm>(blank())
let pristine = JSON.stringify(form)
const dirty = computed(() => JSON.stringify(form) !== pristine)

const path = ref<CategoryItem[]>([])
const category = ref<CategoryDetail | null>(null)
const attributesLoading = ref(false)
const attributesFailed = ref(false)
const missingParts = ref<('pickupAddress' | 'payout')[]>([])
const setupKnownIncomplete = ref(false)
const errors = reactive<Record<string, string>>({})
const saving = ref(false)
const failedCode = ref('')
const published = ref<ProductCreated | null>(null)
// One key per form session, reused on a retry after a network error or 5xx (technical-design D-3).
let idempotencyKey = crypto.randomUUID()
/** Price and stock typed before the first option, carried into every new row (ui-design *options and variants*). */
let seed: { price: number | null; stock: string } | null = null

const attributes = computed(() => category.value?.attributes ?? [])
const tooMany = computed(() => form.options.length > 0 && gridSize(form.options) > LIMITS.variants)
const sizes = computed(() => form.options.map((o) => distinctValues(o).length).join(' × '))
const errorList = computed(() => Object.entries(errors).filter(([, message]) => message))

// ---- loading ----

onMounted(async () => {
  const setup = await loadShopSetup()
  if (setup.ok) {
    missingParts.value = [
      ...(setup.data.pickupAddress ? [] : ['pickupAddress' as const]),
      ...(setup.data.payout ? [] : ['payout' as const]),
    ]
    setupKnownIncomplete.value = missingParts.value.length > 0
  }
})

// ---- category ----

async function chooseCategory() {
  const chosen = await openModal<CategoryItem[]>(CategoryPicker, { initialPath: path.value })
  const leaf = chosen?.[chosen.length - 1]
  if (!chosen || !leaf || leaf.id === form.categoryId) return
  const filled = Object.values(form.attributes).some(
    (a) => a.valueIds.length + a.texts.filter((x) => x.trim()).length > 0,
  )
  if (filled && category.value) {
    const confirmed = await openModal<boolean>(ConfirmModal, {
      title: t('products.changeCategory.title'),
      body: t('products.changeCategory.body', { name: nameOf(category.value) }),
      cancelLabel: t('products.changeCategory.keep'),
      confirmLabel: t('products.changeCategory.change'),
    })
    if (!confirmed) return
  }
  path.value = chosen
  form.categoryId = leaf.id
  form.attributes = {}
  delete errors.categoryId
  await fetchAttributes()
}

async function fetchAttributes() {
  if (!form.categoryId) return
  category.value = null
  attributesFailed.value = false
  attributesLoading.value = true
  const result = await loadCategory(form.categoryId)
  attributesLoading.value = false
  if (result.ok) {
    category.value = result.data
    for (const a of result.data.attributes) form.attributes[a.id] ??= { valueIds: [], texts: [] }
  } else {
    attributesFailed.value = true
  }
}

// ---- attributes ----

const entriesOf = (id: number): ComboboxEntry[] => [
  ...(form.attributes[id]?.valueIds ?? []).map((value) => ({ value })),
  ...(form.attributes[id]?.texts ?? []).map((text) => ({ text })),
]
function setEntries(id: number, entries: ComboboxEntry[]) {
  form.attributes[id] = {
    valueIds: entries.flatMap((e) => (e.value !== undefined ? [e.value] : [])),
    texts: entries.flatMap((e) => (e.text !== undefined ? [e.text] : [])),
  }
  delete errors[`attributes[${id}]`]
}
function setText(id: number, text: string) {
  form.attributes[id] = { valueIds: [], texts: [text] }
  delete errors[`attributes[${id}]`]
}
const attributeHint = (a: CategoryDetail['attributes'][number]) => {
  const parts: string[] = []
  if (a.kind === 'text') parts.push(t('products.attributes.textHelp'))
  if (a.selection === 'multiple')
    parts.push(
      t('products.attributes.multipleHelp', {
        max: a.maxValues ?? 0,
        count: entriesOf(a.id).length,
      }),
    )
  if (a.allowsCustomValue) parts.push(t('products.attributes.customHelp'))
  return parts.join(' ')
}

// ---- options and variants ----

watch(
  () => JSON.stringify(form.options),
  () => {
    const rows = rebuildGrid(form.options, form.variants)
    if (seed) {
      for (const row of rows)
        if (row.price === null && row.stock === '')
          Object.assign(row, { price: seed.price, stock: seed.stock })
    }
    form.variants = rows
  },
)

function addOption() {
  if (form.options.length >= LIMITS.options) return
  if (form.options.length === 0) seed = { ...form.single }
  form.options.push({ name: '', values: [''] })
}
function removeOption(i: number) {
  form.options.splice(i, 1)
  if (form.options.length === 0) {
    const first = form.variants[0]
    form.single = first ? { price: first.price, stock: first.stock } : form.single
    seed = null
  }
}
function setValue(i: number, j: number, value: string) {
  const option = form.options[i]
  if (!option) return
  option.values[j] = value
  // The list always ends with one empty "Add a value" input (ui-design U-19).
  if (j === option.values.length - 1 && value !== '') option.values.push('')
  delete errors[`options[${i}].values[${j}]`]
}
function removeValue(i: number, j: number) {
  form.options[i]?.values.splice(j, 1)
}
function setPrice(k: number, value: number | null) {
  const row = form.variants[k]
  if (row) row.price = value
  delete errors[`variants[${k}].price`]
}
function setStock(k: number, value: string) {
  const row = form.variants[k]
  if (row) row.stock = value
  delete errors[`variants[${k}].stock`]
}
function applyAll(price: number | null, stock: string) {
  for (const row of form.variants) {
    if (price !== null) row.price = price
    if (stock !== '') row.stock = stock
  }
}
const matrixRows = computed(() =>
  form.variants.map((v, k) => ({
    ...v,
    priceError: errors[`variants[${k}].price`],
    stockError: errors[`variants[${k}].stock`],
  })),
)

// ---- validation and publish ----

function message(key: string, args?: Record<string, number>) {
  const formatted = Object.fromEntries(
    Object.entries(args ?? {}).map(([k, v]) => [k, key === 'priceRange' ? money(v) : number(v)]),
  )
  return t(`products.errors.${key}`, formatted)
}

function checkField(field: string) {
  const problem = checkForm(form, attributes.value).find((p) => p.field === field)
  if (problem) errors[field] = message(problem.key, problem.args)
  else delete errors[field]
}

async function focusFirstInvalid() {
  await nextTick()
  document.querySelector<HTMLElement>('[data-form=product] [aria-invalid=true]')?.focus()
}

function showServerDetails(details: FieldProblem[]) {
  for (const detail of details)
    errors[detail.field] = detail.message ?? t('products.errors.invalid')
}

async function publish() {
  for (const key of Object.keys(errors)) delete errors[key]
  failedCode.value = ''
  const problems = checkForm(form, attributes.value)
  if (problems.length > 0) {
    for (const p of problems) errors[p.field] ??= message(p.key, p.args)
    return focusFirstInvalid()
  }

  saving.value = true
  const result = await publishProduct(toRequest(form, attributes.value), idempotencyKey)
  saving.value = false
  if (result.ok) {
    published.value = result.data
    pristine = JSON.stringify(form)
    return
  }
  const { status, code, details } = result.failure
  if (status === 401) {
    session.markSignedOut()
    globalThis.location.assign(`/bff/login?returnUrl=${encodeURIComponent('/products/new')}`)
  } else if (status === 403) {
    await session.refresh()
    await router.replace('/')
  } else if (status === 409 && code === 'catalog.shop_not_ready') {
    // Snapshot lag (technical-design §8): name the parts; publish stays enabled for a retry.
    missingParts.value = details.flatMap((d) =>
      d.code === 'catalog.shop_pickup_address_missing'
        ? ['pickupAddress' as const]
        : d.code === 'catalog.shop_payout_missing'
          ? ['payout' as const]
          : [],
    )
  } else if (status === 400 && details.some((d) => d.field !== 'Idempotency-Key')) {
    showServerDetails(details)
    return focusFirstInvalid()
  } else {
    failedCode.value = code
  }
}

function createAnother() {
  Object.assign(form, blank())
  path.value = []
  category.value = null
  seed = null
  published.value = null
  idempotencyKey = crypto.randomUUID()
  pristine = JSON.stringify(form)
}

// ---- leave guard (AC-012-1.18) ----

const guarding = computed(() => dirty.value && !published.value)
onBeforeRouteLeave(async () => {
  if (!guarding.value) return true
  return (
    (await openModal<boolean>(ConfirmModal, {
      title: t('products.leave.title'),
      body: t('products.leave.body'),
      cancelLabel: t('products.leave.stay'),
      confirmLabel: t('products.leave.leave'),
    })) === true
  )
})
function onBeforeUnload(event: BeforeUnloadEvent) {
  event.preventDefault()
}
watch(guarding, (on) => {
  if (on) globalThis.addEventListener('beforeunload', onBeforeUnload)
  else globalThis.removeEventListener('beforeunload', onBeforeUnload)
})
onBeforeUnmount(() => globalThis.removeEventListener('beforeunload', onBeforeUnload))

const counter = (n: number, max: number) => `${number(n)} / ${number(max)}`
</script>

<template>
  <PageHeader
    :title="t('products.title')"
    :nav-label="t('common.breadcrumb')"
    :crumbs="[
      { label: t('common.home'), to: '/' },
      { label: t('products.crumb') },
      { label: t('products.title') },
    ]"
  />

  <Card v-if="published" class="mx-auto max-w-xl" data-testid="published">
    <div class="flex flex-col items-center gap-3 py-4 text-center">
      <CircleCheck class="size-12 text-feedback-success-icon" aria-hidden="true" />
      <h2 class="text-lg font-semibold text-text-primary">{{ t('products.published.title') }}</h2>
      <p class="text-sm text-text-primary" data-testid="published-title">{{ published.title }}</p>
      <p class="text-sm text-text-muted" data-testid="published-summary">
        {{
          t('products.published.summary', {
            variants: t('products.published.variants', published.variantCount),
            stock: number(published.totalStock),
          })
        }}
      </p>
      <div class="mt-2 flex w-full flex-col-reverse gap-3 sm:w-auto sm:flex-row">
        <Button
          variant="secondary"
          href="/"
          class="w-full sm:w-auto"
          data-testid="back-dashboard"
          >{{ t('products.published.back') }}</Button
        >
        <Button class="w-full sm:w-auto" data-testid="create-another" @click="createAnother">{{
          t('products.published.another')
        }}</Button>
      </div>
    </div>
  </Card>

  <form v-else class="max-w-5xl space-y-6" data-form="product" novalidate @submit.prevent="publish">
    <Alert
      v-if="missingParts.length > 0"
      variant="warning"
      :title="t('products.notReady.title')"
      data-testid="not-ready"
    >
      <template #action>
        <p class="text-text-secondary">
          {{
            t('products.notReady.missing', {
              parts: missingParts.map((p) => t(`products.notReady.${p}`)).join(', '),
            })
          }}
        </p>
        <RouterLink
          to="/settings/pickup-payout"
          class="mt-1 inline-block font-medium text-text-link underline underline-offset-2"
          data-testid="not-ready-link"
        >
          {{ t('products.notReady.link') }}
        </RouterLink>
      </template>
    </Alert>
    <Alert
      v-if="failedCode"
      variant="error"
      :title="t('products.errors.failed')"
      :message="t('products.errors.support', { code: failedCode })"
      data-testid="publish-failed"
    />
    <Alert
      v-if="errorList.length >= 3"
      variant="error"
      :title="t('products.errors.summary', { n: errorList.length })"
      data-testid="error-summary"
    >
      <template #action>
        <ul class="list-disc pl-5">
          <li v-for="[field, text] in errorList" :key="field">{{ text }}</li>
        </ul>
      </template>
    </Alert>

    <fieldset :disabled="saving" class="space-y-6">
      <Card :title="t('products.category.title')" data-testid="category-card">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <p v-if="path.length === 0" class="text-sm text-text-muted">
            {{ t('products.category.none') }}
          </p>
          <p
            v-else
            class="flex flex-wrap items-center gap-1 text-sm text-text-primary"
            data-testid="category-path"
          >
            <template v-for="(item, i) in path" :key="item.id">
              <ChevronRight v-if="i > 0" class="size-4 text-text-muted" aria-hidden="true" />
              <span>{{ nameOf(item) }}</span>
            </template>
          </p>
          <Button
            :variant="path.length === 0 ? 'primary-outline' : 'secondary'"
            :aria-invalid="errors.categoryId ? true : undefined"
            data-testid="choose-category"
            @click="chooseCategory"
          >
            {{ path.length === 0 ? t('products.category.choose') : t('products.category.change') }}
          </Button>
        </div>
        <p v-if="errors.categoryId" role="alert" class="mt-2 text-xs text-feedback-error-fg">
          {{ errors.categoryId }}
        </p>
        <p v-else class="mt-2 text-xs text-text-muted">{{ t('products.category.help') }}</p>
      </Card>

      <Card :title="t('products.basic.title')">
        <div class="space-y-5">
          <div>
            <Input
              v-model="form.title"
              :label="t('products.basic.name')"
              :error="errors.title"
              :hint="t('products.basic.nameHelp')"
              :maxlength="LIMITS.titleMax"
              required
              data-testid="title"
              @blur="checkField('title')"
            />
            <p
              class="mt-1 text-right text-xs text-text-muted"
              :aria-live="LIMITS.titleMax - codePoints(form.title) <= 10 ? 'polite' : undefined"
              data-testid="title-count"
            >
              {{ counter(codePoints(form.title), LIMITS.titleMax) }}
            </p>
          </div>
          <div>
            <!-- Plain text: the description is never rendered as HTML (BR-012-12, AC-012-1.17). -->
            <TextArea
              v-model="form.description"
              :label="t('products.basic.description')"
              :error="errors.description"
              :hint="t('products.basic.descriptionHelp')"
              :rows="8"
              :maxlength="LIMITS.descriptionMax"
              required
              data-testid="description"
              @blur="checkField('description')"
            />
            <p
              class="mt-1 text-right text-xs text-text-muted"
              :aria-live="
                LIMITS.descriptionMax - codePoints(form.description) <= 10 ? 'polite' : undefined
              "
            >
              {{ counter(codePoints(form.description), LIMITS.descriptionMax) }}
            </p>
          </div>
        </div>
      </Card>

      <Card data-testid="attributes-card">
        <template #header>
          <h2 class="text-md font-medium text-text-primary">
            {{ t('products.attributes.title') }}
          </h2>
          <p class="mt-1 text-sm text-text-muted">{{ t('products.attributes.requiredNote') }}</p>
        </template>
        <p v-if="!form.categoryId" class="text-sm text-text-muted">
          {{ t('products.attributes.chooseFirst') }}
        </p>
        <div
          v-else-if="attributesLoading"
          class="grid gap-5 md:grid-cols-2"
          aria-busy="true"
          data-testid="attributes-loading"
        >
          <Skeleton v-for="n in 4" :key="n" class="h-11" />
        </div>
        <Alert
          v-else-if="attributesFailed"
          variant="error"
          :title="t('products.attributes.loadFailed')"
        >
          <template #action>
            <Button variant="secondary" size="sm" @click="fetchAttributes">{{
              t('products.picker.retry')
            }}</Button>
          </template>
        </Alert>
        <p v-else-if="attributes.length === 0" class="text-sm text-text-muted">
          {{ t('products.attributes.none') }}
        </p>
        <div v-else class="grid gap-5 md:grid-cols-2">
          <template v-for="a in attributes" :key="a.id">
            <Input
              v-if="a.kind === 'text'"
              :model-value="form.attributes[a.id]?.texts[0] ?? ''"
              :label="nameOf(a)"
              :required="a.required"
              :hint="attributeHint(a)"
              :error="errors[`attributes[${a.id}]`]"
              :maxlength="LIMITS.attributeText"
              :data-testid="`attribute-${a.id}`"
              :data-kind="a.kind"
              @update:model-value="(v: string) => setText(a.id, v)"
              @blur="checkField(`attributes[${a.id}]`)"
            />
            <Combobox
              v-else
              :model-value="entriesOf(a.id)"
              :options="a.values.map((v) => ({ value: v.id, label: nameOf(v) }))"
              :multiple="a.selection === 'multiple'"
              :max="a.maxValues ?? 1"
              :allows-custom="a.allowsCustomValue"
              :label="nameOf(a)"
              :required="a.required"
              :hint="attributeHint(a)"
              :error="errors[`attributes[${a.id}]`]"
              :no-matches-text="t('products.attributes.noMatches')"
              :use-text-label="t('products.attributes.useText', { text: '{text}' })"
              :remove-label="t('products.attributes.remove', { value: '{value}' })"
              :search-placeholder="t('products.attributes.searchPlaceholder')"
              :clear-label="t('products.attributes.clear', { value: '{value}' })"
              :data-testid="`attribute-${a.id}`"
              :data-kind="`${a.kind}-${a.selection}`"
              @update:model-value="(v: ComboboxEntry[]) => setEntries(a.id, v)"
              @blur="checkField(`attributes[${a.id}]`)"
            />
          </template>
        </div>
      </Card>

      <Card :title="t('products.price.title')">
        <div class="space-y-4">
          <div
            v-for="(option, i) in form.options"
            :key="i"
            class="space-y-3 rounded-lg border border-border-default p-4"
            data-testid="option"
          >
            <div class="flex items-end gap-2">
              <div class="min-w-0 flex-1">
                <Input
                  v-model="option.name"
                  class="w-full"
                  :label="t('products.price.optionName')"
                  :placeholder="t('products.price.optionPlaceholder')"
                  :error="errors[`options[${i}].name`]"
                  :maxlength="LIMITS.optionName"
                  :data-testid="`option-${i}-name`"
                />
              </div>
              <Button
                variant="ghost"
                icon-only
                :start-icon="Trash2"
                :aria-label="t('products.price.removeOption')"
                :data-testid="`option-${i}-remove`"
                @click="removeOption(i)"
              />
            </div>
            <div class="space-y-2">
              <div v-for="(value, j) in option.values" :key="j" class="flex items-start gap-2">
                <div class="min-w-0 flex-1">
                  <Input
                    :model-value="value"
                    :placeholder="
                      j === option.values.length - 1 ? t('products.price.addValue') : undefined
                    "
                    :aria-label="
                      j === option.values.length - 1
                        ? t('products.price.addValue')
                        : `${option.name || t('products.price.optionName')} ${j + 1}`
                    "
                    :error="errors[`options[${i}].values[${j}]`]"
                    :maxlength="LIMITS.optionValue"
                    :data-testid="`option-${i}-value-${j}`"
                    @update:model-value="(v: string) => setValue(i, j, v)"
                  />
                </div>
                <Button
                  v-if="j < option.values.length - 1"
                  variant="ghost"
                  icon-only
                  :start-icon="X"
                  :aria-label="t('products.price.removeValue')"
                  @click="removeValue(i, j)"
                />
              </div>
              <p
                v-if="errors[`options[${i}].values`]"
                role="alert"
                class="text-xs text-feedback-error-fg"
              >
                {{ errors[`options[${i}].values`] }}
              </p>
              <p v-else class="text-xs text-text-muted">{{ t('products.price.valuesHelp') }}</p>
            </div>
          </div>

          <div>
            <Button
              variant="secondary"
              :start-icon="Plus"
              :disabled="form.options.length >= LIMITS.options"
              data-testid="add-option"
              @click="addOption"
              >{{ t('products.price.addOption') }}</Button
            >
            <p v-if="errors.options" role="alert" class="mt-1 text-xs text-feedback-error-fg">
              {{ errors.options }}
            </p>
            <p v-else class="mt-1 text-xs text-text-muted">{{ t('products.price.optionsHelp') }}</p>
          </div>

          <div v-if="form.options.length === 0" class="grid gap-5 md:grid-cols-2">
            <MoneyInput
              v-model="form.single.price"
              :locale="lang"
              :label="t('products.price.price')"
              :hint="
                t('products.price.priceHelp', {
                  min: money(LIMITS.priceMin),
                  max: money(LIMITS.priceMax),
                })
              "
              :error="errors['variants[0].price']"
              required
              data-testid="single-price"
            />
            <Input
              v-model="form.single.stock"
              inputmode="numeric"
              :label="t('products.price.stock')"
              :hint="t('products.price.stockHelp')"
              :error="errors['variants[0].stock']"
              required
              data-testid="single-stock"
            />
          </div>
          <Alert
            v-else-if="tooMany"
            variant="warning"
            :title="t('products.price.tooMany', { sizes, n: gridSize(form.options) })"
            data-testid="too-many"
          />
          <template v-else-if="form.variants.length > 0">
            <VariantMatrix
              :option-names="form.options.map((o) => o.name)"
              :rows="matrixRows"
              :locale="lang"
              :disabled="saving"
              :labels="{
                setForAll: t('products.price.matrix.setForAll'),
                apply: t('products.price.matrix.apply'),
                price: t('products.price.matrix.price'),
                stock: t('products.price.matrix.stock'),
                priceCell: t('products.price.matrix.priceCell', { combination: '{combination}' }),
                stockCell: t('products.price.matrix.stockCell', { combination: '{combination}' }),
              }"
              @price="setPrice"
              @stock="setStock"
              @apply="applyAll"
            />
            <p class="text-xs text-text-muted" aria-live="polite" data-testid="variant-count">
              {{ t('products.price.count', { n: form.variants.length }) }}
            </p>
          </template>
          <p
            v-if="errors.variants"
            role="alert"
            class="text-xs text-feedback-error-fg"
            data-testid="variants-error"
          >
            {{ errors.variants }}
          </p>
        </div>
      </Card>
    </fieldset>

    <div
      class="sticky bottom-0 flex flex-col gap-3 border-t border-border-default bg-bg-surface p-4 sm:flex-row sm:items-center sm:justify-between"
    >
      <p class="text-sm text-text-muted">
        {{ setupKnownIncomplete ? t('products.footer.setupFirst') : t('products.footer.note') }}
      </p>
      <div class="flex flex-col-reverse gap-3 sm:flex-row">
        <Button
          variant="secondary"
          class="w-full sm:w-auto"
          data-testid="cancel"
          @click="router.push('/')"
          >{{ t('products.footer.cancel') }}</Button
        >
        <Button
          type="submit"
          class="w-full sm:w-auto"
          :loading="saving"
          :disabled="setupKnownIncomplete"
          data-testid="publish"
          >{{ t('products.footer.publish') }}</Button
        >
      </div>
    </div>
  </form>
</template>
