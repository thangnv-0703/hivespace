<script setup lang="ts">
// SCR-SEL-004. Create mode (FEAT-012; technical-design §5.11): one request creates the whole product; the form keeps nothing
// server-side before publish (BR-012-1, BR-012-13). Edit mode (FEAT-013; §5.8), with `productId`: the stored product is
// replaced by one save that names the version it was based on. Client checks mirror the server's; its messages win.
import { formatMoney } from '@hivespace/core'
import {
  Alert,
  Button,
  Card,
  Combobox,
  ConfirmModal,
  Input,
  MoneyInput,
  Badge,
  PageHeader,
  Skeleton,
  TextArea,
  VariantMatrix,
  useModal,
  type ComboboxEntry,
} from '@hivespace/ui'
import { ChevronRight, CircleCheck, Eye, EyeOff, MinusCircle, PackageX, Plus, Trash2, X } from '@lucide/vue'
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { useI18n } from 'vue-i18n'
import { onBeforeRouteLeave, useRouter } from 'vue-router'

import {
  loadCategory,
  loadProduct,
  loadShopSetup,
  publishProduct,
  saveProduct,
  type CategoryDetail,
  type CategoryItem,
  type FieldProblem,
  type ProductCreated,
  type ProductDetail,
  type ProductStatus,
} from './api'
import CategoryPicker from './CategoryPicker.vue'
import { lastListUrl } from './listQuery'
import {
  LIMITS,
  afterSave,
  changeProblem,
  checkForm,
  codePoints,
  distinctValues,
  fromProduct,
  gridSize,
  matchSaved,
  rebase,
  rebuildEditGrid,
  rebuildGrid,
  removedVariants,
  sameOptions,
  startEdit,
  stockChanged,
  toRequest,
  toUpdateRequest,
  type ChangeProblem,
  type EditSession,
  type ProductForm,
  type Saved,
  type ShopPart,
} from './model'
import { useProductsSession } from './sessionPort'
import { useProductActions } from './useProductActions'

const props = defineProps<{ productId?: string }>()
// The wrapper page gives each product its own editor, so the mode never changes while this one lives.
const editing = props.productId !== undefined

const { t, locale } = useI18n()
const router = useRouter()
const session = useProductsSession()
const { openModal } = useModal()
const { leftTheSession, changeStatus, notify } = useProductActions()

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
/** The form without unanswered attributes, which appear when a category's definitions arrive. */
const snapshot = () =>
  JSON.stringify({
    ...form,
    attributes: Object.fromEntries(
      Object.entries(form.attributes).filter(([, a]) => a.valueIds.length + a.texts.filter((x) => x.trim()).length > 0),
    ),
  })
const pristine = ref(snapshot())
const dirty = computed(() => snapshot() !== pristine.value)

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

// ---- edit mode state ----

/** The variants as stored when last read; null in create mode and until the product is loaded. */
const saved = ref<Saved | null>(null)
const loadState = ref<'loading' | 'ready' | 'notFound' | 'failed'>(editing ? 'loading' : 'ready')
const productStatus = ref<ProductStatus>('active')
const storedTitle = ref('')
let editSession: EditSession | null = null
type Notice =
  | { kind: 'notReady'; missing: ShopPart[] }
  | { kind: 'changed' }
  | { kind: 'unavailable' }
  | { kind: 'saveFailed'; code: string }
  | { kind: 'statusFailed' }
const notice = ref<Notice | null>(null)
/** One line per removed variant that still has reserved stock (AC-013-2.6). */
const reservedLines = ref<string[]>([])
const statusBusy = ref(false)

const attributes = computed(() => category.value?.attributes ?? [])
const tooMany = computed(() => form.options.length > 0 && gridSize(form.options) > LIMITS.variants)
const sizes = computed(() => form.options.map((o) => distinctValues(o).length).join(' × '))
const errorList = computed(() => Object.entries(errors).filter(([, message]) => message))

// ---- loading ----

onMounted(async () => {
  // An edit saves without the shop check; only publishing and reactivating need a ready shop (BR-013-9).
  if (editing) return loadForEdit()
  const setup = await loadShopSetup()
  if (setup.ok) {
    missingParts.value = [
      ...(setup.data.pickupAddress ? [] : ['pickupAddress' as const]),
      ...(setup.data.payout ? [] : ['payout' as const]),
    ]
    setupKnownIncomplete.value = missingParts.value.length > 0
  }
})

const returnUrl = () => (editing ? `/products/${props.productId}` : '/products/new')

/** Takes the stored product as the form's content and as the base of the next save. */
function apply(product: ProductDetail) {
  const opened = fromProduct(product)
  saved.value = opened.saved
  Object.assign(form, opened.form)
  for (const a of category.value?.attributes ?? []) form.attributes[a.id] ??= { valueIds: [], texts: [] }
  productStatus.value = product.status
  storedTitle.value = product.title
  pristine.value = snapshot()
}

async function loadForEdit() {
  loadState.value = 'loading'
  const result = await loadProduct(props.productId!)
  if (!result.ok) {
    const problem = changeProblem(result.failure)
    if (await leftTheSession(problem, returnUrl())) return
    loadState.value = problem.kind === 'notFound' ? 'notFound' : 'failed'
    return
  }
  notice.value = null
  reservedLines.value = []
  clearErrors()
  seed = null
  category.value = null
  apply(result.data)
  // A reload keeps the request key and takes the new version.
  editSession = editSession ? rebase(editSession, result.data.version) : startEdit(result.data.version)
  path.value = [{ id: result.data.categoryId, name: result.data.category.name, isLeaf: true }]
  await fetchAttributes()
  loadState.value = 'ready'
  await nextTick()
  document.querySelector<HTMLElement>('h1')?.focus()
}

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
    if (editing) {
      path.value = [
        ...result.data.path.map((p) => ({ ...p, isLeaf: false })),
        { id: result.data.id, name: result.data.name, isLeaf: true },
      ]
    }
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
    if (saved.value) {
      form.variants = form.options.length === 0 ? [] : rebuildEditGrid(form.options, form.variants, saved.value)
      return
    }
    const rows = rebuildGrid(form.options, form.variants)
    if (seed) {
      for (const row of rows)
        if (row.price === null && row.stock === '')
          Object.assign(row, { price: seed.price, stock: seed.stock })
    }
    form.variants = rows
  },
)

/** Changing which options a saved product has replaces its variants, so the seller is asked first (AC-013-2.7, U-28). */
async function confirmReplace(change: 'add' | 'remove') {
  if (!saved.value || !sameOptions(form.options, saved.value)) return true
  return (
    (await openModal<boolean>(ConfirmModal, {
      title: t('products.edit.replace.title'),
      body: t(`products.edit.replace.${change}`, { n: number(saved.value.variants.length) }),
      cancelLabel: t('products.edit.replace.keep'),
      confirmLabel: t('products.edit.replace.confirm'),
    })) === true
  )
}
/** Empties every row; options back as saved get their saved prices and stock again. */
function startOver() {
  if (!saved.value) return
  const kept = form.options.length === 0 ? matchSaved(form.options, saved.value, []) : undefined
  form.single = kept ? { price: kept.price, stock: kept.stock ? String(kept.stock.onHand) : '' } : { price: null, stock: '' }
  form.variants = []
}

async function addOption() {
  if (form.options.length >= LIMITS.options) return
  if (editing) {
    if (!(await confirmReplace('add'))) return
    form.options.push({ name: '', values: [''] })
    startOver()
    return
  }
  if (form.options.length === 0) seed = { ...form.single }
  form.options.push({ name: '', values: [''] })
}
async function removeOption(i: number) {
  if (editing) {
    if (!(await confirmReplace('remove'))) return
    form.options.splice(i, 1)
    startOver()
    return
  }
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
    if (stock !== '' && !stockUnknownFor(row.combination)) row.stock = stock
  }
}

// ---- edit mode: stock beside each row ----

const keptRow = (combination: string[]) => (saved.value ? matchSaved(form.options, saved.value, combination) : undefined)
/** A kept variant whose stock could not be loaded: its input stays empty and disabled. */
const stockUnknownFor = (combination: string[]) => keptRow(combination)?.stock === null

/** What the row shows beside its on-hand input; available follows what is typed (AC-013-3.2). */
function stockView(combination: string[], input: string) {
  if (!saved.value) return {}
  const kept = keptRow(combination)
  const stock = kept?.stock
  let available: number | undefined
  if (stock) {
    const typed = Number(input.trim())
    const onHand = input.trim() !== '' && Number.isInteger(typed) && typed >= 0 ? typed : stock.onHand
    available = Math.max(0, onHand - stock.reserved)
  }
  return {
    isNew: !kept,
    reserved: stock ? number(stock.reserved) : undefined,
    available: available === undefined ? undefined : number(available),
    soldOut: available === 0,
    changed: kept ? stockChanged(input, kept) : false,
    stockDisabled: kept ? !kept.stock : false,
  }
}
const singleStock = computed(() => stockView([], form.single.stock))

const replaced = computed(() => !!saved.value && !sameOptions(form.options, saved.value))
const removalNote = computed(() => {
  if (!saved.value || replaced.value) return ''
  const removed = removedVariants(form, saved.value)
  if (removed.length === 0) return ''
  const names = removed.slice(0, 5).map((v) => v.combination.join(' / '))
  if (removed.length > 5) names.push(t('products.edit.removedMore', { k: number(removed.length - 5) }))
  return t('products.edit.removed', { n: number(removed.length), list: names.join(', ') }, removed.length)
})
const stockUnavailable = computed(() => !!saved.value?.variants.some((v) => !v.stock))

/** Asks for the stock again without discarding what the seller typed. */
async function retryStock() {
  const result = await loadProduct(props.productId!)
  if (!result.ok || !saved.value) return
  const wasDirty = dirty.value
  const stocks = new Map(result.data.variants.map((v) => [v.variantId, v.stock]))
  const unknown = new Set(saved.value.variants.filter((v) => !v.stock).map((v) => v.variantId))
  saved.value = {
    ...saved.value,
    variants: saved.value.variants.map((v) => ({ ...v, stock: v.stock ?? stocks.get(v.variantId) ?? null })),
  }
  const rows = form.options.length === 0 ? [{ combination: [] as string[], target: form.single }] : form.variants.map((v) => ({ combination: v.combination, target: v }))
  for (const { combination, target } of rows) {
    const kept = keptRow(combination)
    if (kept?.stock && unknown.has(kept.variantId)) target.stock = String(kept.stock.onHand)
  }
  if (!wasDirty) pristine.value = snapshot()
}
const matrixRows = computed(() =>
  form.variants.map((v, k) => ({
    ...v,
    ...stockView(v.combination, v.stock),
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
  const problem = checkForm(form, attributes.value, saved.value ?? undefined).find((p) => p.field === field)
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

function clearErrors() {
  for (const key of Object.keys(errors)) delete errors[key]
}

/** Runs the client checks; true when the form may be sent. */
function passesChecks() {
  clearErrors()
  const problems = checkForm(form, attributes.value, saved.value ?? undefined)
  for (const p of problems) errors[p.field] ??= message(p.key, p.args)
  if (problems.length > 0) void focusFirstInvalid()
  return problems.length === 0
}

const noticeSlot = () => document.querySelector<HTMLElement>('[data-testid=editor-notice]')

async function showSaveProblem(problem: ChangeProblem, code: string) {
  if (problem.kind === 'notFound') {
    loadState.value = 'notFound'
  } else if (problem.kind === 'changed' || problem.kind === 'unavailable') {
    notice.value = { kind: problem.kind }
    await nextTick()
    noticeSlot()?.focus()
  } else if (problem.kind === 'reserved') {
    for (const cell of problem.cells) errors[cell.field] = cell.message ?? t('products.errors.invalid')
    reservedLines.value = problem.removed.map((r) => {
      const name = saved.value?.variants.find((v) => v.variantId === r.variantId)?.combination.join(' / ')
      return `${name || t('products.list.defaultVariant')}: ${r.message ?? t('products.errors.invalid')}`
    })
    await focusFirstInvalid()
  } else if (problem.kind === 'invalid' && problem.details.some((d) => d.field !== 'version' && d.field !== 'Idempotency-Key')) {
    showServerDetails(problem.details)
    await focusFirstInvalid()
  } else {
    notice.value = { kind: 'saveFailed', code }
  }
}

async function saveChanges() {
  // Without the category's definitions the attributes cannot be sent, and sending none would clear them.
  if (!saved.value || !editSession || !category.value || saving.value || !passesChecks()) return
  notice.value = null
  reservedLines.value = []
  saving.value = true
  const body = toUpdateRequest(form, attributes.value, saved.value, editSession.version)
  const result = await saveProduct(props.productId!, body, editSession.key)
  saving.value = false
  if (result.ok) {
    apply(result.data)
    editSession = afterSave(result.data.version)
    notify({ variant: 'success', title: t('products.edit.saved') })
    return
  }
  const problem = changeProblem(result.failure)
  if (await leftTheSession(problem, returnUrl())) return
  await showSaveProblem(problem, result.failure.code)
}

async function setStatus(status: ProductStatus) {
  const outcome = await changeStatus({ productId: props.productId!, title: storedTitle.value }, status, {
    returnUrl: returnUrl(),
    onStart: () => (statusBusy.value = true),
  })
  statusBusy.value = false
  if (!outcome) return
  if (outcome.ok) {
    productStatus.value = outcome.result.status
    // The status change made a new version; the next save is based on it.
    if (editSession) editSession = rebase(editSession, outcome.result.version)
    notice.value = null
  } else {
    notice.value = outcome.problem.kind === 'notReady' ? { kind: 'notReady', missing: outcome.problem.missing } : { kind: 'statusFailed' }
  }
}

async function publish() {
  failedCode.value = ''
  if (!passesChecks()) return

  saving.value = true
  const result = await publishProduct(toRequest(form, attributes.value), idempotencyKey)
  saving.value = false
  if (result.ok) {
    published.value = result.data
    pristine.value = snapshot()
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
  pristine.value = snapshot()
}

// ---- leave guard (AC-012-1.18) ----

const guarding = computed(() => loadState.value === 'ready' && dirty.value && !published.value)
onBeforeRouteLeave(async () => {
  if (!guarding.value) return true
  return (
    (await openModal<boolean>(ConfirmModal, {
      title: t('products.leave.title'),
      body: editing ? t('products.edit.leaveBody') : t('products.leave.body'),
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
    v-if="!editing"
    :title="t('products.title')"
    :nav-label="t('common.breadcrumb')"
    :crumbs="[
      { label: t('common.home'), to: '/' },
      { label: t('products.crumb') },
      { label: t('products.title') },
    ]"
  />
  <PageHeader
    v-else
    :title="t('products.edit.title')"
    :nav-label="t('common.breadcrumb')"
    :crumbs="[
      { label: t('common.home'), to: '/' },
      { label: t('products.crumb'), to: lastListUrl() },
      ...(loadState === 'ready' ? [{ label: storedTitle }] : []),
    ]"
  >
    <template v-if="loadState === 'ready'" #badge>
      <Badge :tone="productStatus === 'active' ? 'success' : 'neutral'" size="sm" data-testid="product-status">{{
        t(`products.status.${productStatus}`)
      }}</Badge>
    </template>
    <template v-if="loadState === 'ready'" #actions>
      <Button
        variant="secondary"
        class="w-full sm:w-auto"
        :start-icon="productStatus === 'active' ? EyeOff : Eye"
        :loading="statusBusy"
        :disabled="saving"
        data-testid="status-action"
        @click="setStatus(productStatus === 'active' ? 'inactive' : 'active')"
        >{{ t(productStatus === 'active' ? 'products.status.deactivate' : 'products.status.reactivate') }}</Button
      >
    </template>
  </PageHeader>

  <div v-if="loadState === 'loading'" class="max-w-5xl space-y-6" aria-busy="true" data-testid="editor-loading">
    <Card><Skeleton class="h-11" /></Card>
    <Card><div class="space-y-5"><Skeleton class="h-11" /><Skeleton class="h-40" /></div></Card>
    <Card><div class="grid gap-5 md:grid-cols-2"><Skeleton v-for="n in 4" :key="n" class="h-11" /></div></Card>
    <Card><div class="space-y-3"><Skeleton v-for="n in 4" :key="n" class="h-11" /></div></Card>
  </div>

  <div v-else-if="loadState === 'notFound'" class="flex flex-col items-center gap-3 py-12 text-center" data-testid="product-not-found">
    <PackageX class="size-12 text-text-muted" aria-hidden="true" />
    <h2 class="text-md font-medium text-text-primary">{{ t('products.edit.notFound.title') }}</h2>
    <p class="text-sm text-text-muted">{{ t('products.edit.notFound.body') }}</p>
    <Button variant="secondary" @click="router.push('/products')">{{ t('products.edit.notFound.back') }}</Button>
  </div>

  <Alert v-else-if="loadState === 'failed'" variant="error" :title="t('products.edit.loadFailed')">
    <template #action>
      <Button variant="secondary" size="sm" data-testid="load-retry" @click="loadForEdit">{{ t('products.picker.retry') }}</Button>
    </template>
  </Alert>

  <Card v-else-if="published" class="mx-auto max-w-xl" data-testid="published">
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
        <Button
          variant="secondary"
          class="w-full sm:w-auto"
          data-testid="view-products"
          @click="router.push('/products')"
          >{{ t('products.published.view') }}</Button
        >
        <Button class="w-full sm:w-auto" data-testid="create-another" @click="createAnother">{{
          t('products.published.another')
        }}</Button>
      </div>
    </div>
  </Card>

  <form
    v-else
    class="max-w-5xl space-y-6"
    data-form="product"
    novalidate
    @submit.prevent="editing ? saveChanges() : publish()"
  >
    <div v-if="notice" tabindex="-1" data-testid="editor-notice">
      <Alert v-if="notice.kind === 'notReady'" variant="warning" :title="t('products.status.notReadyProduct')" data-testid="status-not-ready">
        <template #action>
          <p class="text-text-secondary">
            {{ t('products.notReady.missing', { parts: notice.missing.map((p) => t(`products.notReady.${p}`)).join(', ') }) }}
          </p>
          <RouterLink to="/settings/pickup-payout" class="mt-1 inline-block font-medium text-text-link underline underline-offset-2" data-testid="not-ready-link">
            {{ t('products.notReady.link') }}
          </RouterLink>
        </template>
      </Alert>
      <Alert
        v-else-if="notice.kind === 'changed'"
        variant="error"
        :title="t('products.edit.changedTitle')"
        :message="t('products.edit.changedBody')"
        data-testid="changed-elsewhere"
      >
        <template #action>
          <Button variant="secondary" size="sm" data-testid="reload" @click="loadForEdit">{{ t('products.edit.reload') }}</Button>
        </template>
      </Alert>
      <Alert v-else-if="notice.kind === 'unavailable'" variant="error" :title="t('products.edit.saveUnavailable')" data-testid="save-unavailable" />
      <Alert
        v-else-if="notice.kind === 'saveFailed'"
        variant="error"
        :title="t('products.edit.saveFailed')"
        :message="t('products.errors.support', { code: notice.code })"
        data-testid="save-failed"
      />
      <Alert v-else variant="error" :title="t('products.list.actionFailed', { title: storedTitle })" data-testid="status-failed" />
    </div>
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
      :title="t(editing ? 'products.edit.errorSummary' : 'products.errors.summary', { n: errorList.length })"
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
          <Alert v-if="stockUnavailable" variant="warning" :title="t('products.edit.stockUnavailable')" data-testid="stock-unavailable">
            <template #action>
              <Button variant="secondary" size="sm" data-testid="stock-retry" @click="retryStock">{{ t('products.picker.retry') }}</Button>
            </template>
          </Alert>
          <Alert v-if="reservedLines.length > 0" variant="error" :title="t('products.edit.reservedTitle')" data-testid="reserved-alert">
            <template #action>
              <ul class="list-disc pl-5 text-text-secondary">
                <li v-for="line in reservedLines" :key="line">{{ line }}</li>
              </ul>
              <p class="mt-1 text-text-secondary">{{ t('products.edit.reservedHint') }}</p>
            </template>
          </Alert>
          <Alert
            v-if="replaced && saved"
            variant="warning"
            :title="t('products.edit.replaced', { n: number(saved.variants.length) })"
            data-testid="replacement-warning"
          />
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
            <div>
              <Input
                v-model="form.single.stock"
                inputmode="numeric"
                :label="editing ? t('products.edit.matrix.onHand') : t('products.price.stock')"
                :hint="
                  singleStock.reserved !== undefined
                    ? t('products.edit.stockLine', { reserved: singleStock.reserved, available: singleStock.available ?? '—' })
                    : t('products.price.stockHelp')
                "
                :error="errors['variants[0].stock']"
                :disabled="singleStock.stockDisabled"
                required
                data-testid="single-stock"
              />
            </div>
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
              :stock-columns="editing"
              :labels="{
                setForAll: t('products.price.matrix.setForAll'),
                apply: t('products.price.matrix.apply'),
                price: t('products.price.matrix.price'),
                stock: t(editing ? 'products.edit.matrix.onHand' : 'products.price.matrix.stock'),
                priceCell: t('products.price.matrix.priceCell', { combination: '{combination}' }),
                stockCell: t(editing ? 'products.edit.matrix.onHandCell' : 'products.price.matrix.stockCell', {
                  combination: '{combination}',
                }),
                reserved: t('products.edit.matrix.reserved'),
                available: t('products.edit.matrix.available'),
                newBadge: t('products.edit.matrix.new'),
                soldOut: t('products.edit.matrix.soldOut'),
                changed: t('products.edit.matrix.changed'),
                stockDescription: t('products.edit.matrix.description', {
                  reserved: '{reserved}',
                  available: '{available}',
                }),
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
            v-if="removalNote"
            class="flex items-start gap-2 text-xs text-text-muted"
            aria-live="polite"
            data-testid="removal-note"
          >
            <MinusCircle class="size-4 shrink-0" aria-hidden="true" />{{ removalNote }}
          </p>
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
      <p class="text-sm text-text-muted" data-testid="footer-note">
        <template v-if="editing">{{ t(productStatus === 'active' ? 'products.edit.noteActive' : 'products.edit.noteInactive') }}</template>
        <template v-else>{{ setupKnownIncomplete ? t('products.footer.setupFirst') : t('products.footer.note') }}</template>
      </p>
      <div class="flex flex-col-reverse gap-3 sm:flex-row">
        <Button
          variant="secondary"
          class="w-full sm:w-auto"
          data-testid="cancel"
          @click="router.push(editing ? lastListUrl() : '/')"
          >{{ t('products.footer.cancel') }}</Button
        >
        <Button
          type="submit"
          class="w-full sm:w-auto"
          :loading="saving"
          :disabled="editing ? !category || statusBusy : setupKnownIncomplete"
          data-testid="publish"
          >{{ t(editing ? 'products.edit.save' : 'products.footer.publish') }}</Button
        >
      </div>
    </div>
  </form>
</template>
