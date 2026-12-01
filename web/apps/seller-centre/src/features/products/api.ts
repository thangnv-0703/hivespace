// The only file in this feature that imports the generated clients (dev-standards §8.4). The identity client is configured by the
// auth feature's api.ts; the catalog client is configured here, the one place the seller centre calls Catalog.
import {
  createProduct as createProductCall,
  getCategory,
  getMyProduct,
  listCategories,
  listMyProducts,
  setMyProductStatus,
  setMyProductStock,
  updateMyProduct,
  type CreateProductRequest,
  type ListMyProductsData,
  type ProductDetail,
  type ProductStatus,
  type ProductStatusResult,
  type ProductSummaryPage,
  type StockList,
  type StockTargetInput,
  type UpdateProductRequest,
} from '@hivespace/api-client/catalog'
import { client as catalogClient } from '@hivespace/api-client/catalog/client'
import { getMyShop } from '@hivespace/api-client/identity'

import type { CategoryAttribute } from './model'

// Same origin as the page: the gateway serves the SPA and the API on this host (ADR-0027). Every call carries the CSRF header.
catalogClient.setConfig({ baseUrl: globalThis.location?.origin ?? '', headers: { 'X-HS-CSRF': '1' } })

export type { ProductDetail, ProductStatus, ProductStatusResult, ProductSummary, ProductSummaryPage, StockList, VariantDetail } from '@hivespace/api-client/catalog'

export type ProductListQuery = NonNullable<ListMyProductsData['query']>

export interface FieldProblem {
  field: string
  code: string
  message?: string
}

/** `status` 0 means the request never got an answer (network failure). */
export interface Failure {
  status: number
  code: string
  message?: string
  details: FieldProblem[]
}

export type Outcome<T> = { ok: true; data: T } | { ok: false; failure: Failure }

export interface Name {
  vi: string
  en: string
}

export interface CategoryItem {
  id: number
  name: Name
  isLeaf: boolean
}

export interface CategoryDetail {
  id: number
  name: Name
  isLeaf: boolean
  path: { id: number; name: Name }[]
  attributes: CategoryAttribute[]
}

export interface ShopSetup {
  pickupAddress: boolean
  payout: boolean
}

export interface ProductCreated {
  productId: string
  title: string
  status: 'active'
  variantCount: number
  totalStock: number
}

interface Result<T> {
  data?: T
  error?: { code?: string; message?: string; details?: FieldProblem[] }
  response?: Response
}

const language = () => (globalThis.document?.documentElement.lang === 'en' ? 'en' : 'vi') as 'vi' | 'en'
const headers = () => ({ 'X-HS-CSRF': '1', 'Accept-Language': language() })

async function run<T>(call: () => Promise<Result<T>>): Promise<Outcome<T>> {
  let result: Result<T>
  try {
    result = await call()
  } catch {
    return { ok: false, failure: { status: 0, code: 'network', details: [] } }
  }
  if (result.error || !result.response?.ok) {
    return {
      ok: false,
      failure: {
        status: result.response?.status ?? 0,
        code: result.error?.code ?? 'common.internal',
        message: result.error?.message,
        details: result.error?.details ?? [],
      },
    }
  }
  return { ok: true, data: result.data as T }
}

/** The picker's columns: the roots, or one category's children (FEAT-014 D-4). */
export const loadChildren = (parentId?: number) =>
  run<CategoryItem[]>(async () => {
    const result = (await listCategories({ query: parentId === undefined ? {} : { parentId }, headers: headers() })) as Result<{ items: CategoryItem[] }>
    return { ...result, data: result.data?.items }
  })

/** A chosen leaf with its path and effective attributes (FR-CAT-023). */
export const loadCategory = (id: number) => run<CategoryDetail>(() => getCategory({ path: { id }, headers: headers() }) as Promise<Result<CategoryDetail>>)

/** Shop readiness up front (ui-design U-20); the create's 409 stays the authority. */
export const loadShopSetup = () =>
  run<ShopSetup>(async () => {
    const result = (await getMyShop({ headers: headers() })) as Result<{ setup: ShopSetup }>
    return { ...result, data: result.data?.setup }
  })

/** SCR-SEL-004 publish: one key per form session, reused on a retry (technical-design D-3). */
export const publishProduct = (body: CreateProductRequest, idempotencyKey: string) =>
  run<ProductCreated>(
    () => createProductCall({ body, headers: { ...headers(), 'Idempotency-Key': idempotencyKey } }) as Promise<Result<ProductCreated>>,
  )

/** SCR-SEL-003: one page of the seller's own products. */
export const loadProducts = (query: ProductListQuery) =>
  run<ProductSummaryPage>(() => listMyProducts({ query, headers: headers() }) as Promise<Result<ProductSummaryPage>>)

export const loadProduct = (productId: string) =>
  run<ProductDetail>(() => getMyProduct({ path: { productId }, headers: headers() }) as Promise<Result<ProductDetail>>)

/** SCR-SEL-004 save: one key per editing session, reused on a retry (technical-design D-3). */
export const saveProduct = (productId: string, body: UpdateProductRequest, idempotencyKey: string) =>
  run<ProductDetail>(
    () => updateMyProduct({ path: { productId }, body, headers: { ...headers(), 'Idempotency-Key': idempotencyKey } }) as Promise<Result<ProductDetail>>,
  )

/** The new on-hand totals of the given variants, all or none (technical-design §3.6). */
export const saveStock = (productId: string, variants: StockTargetInput[]) =>
  run<StockList>(() => setMyProductStock({ path: { productId }, body: { variants }, headers: headers() }) as Promise<Result<StockList>>)

export const saveStatus = (productId: string, status: ProductStatus) =>
  run<ProductStatusResult>(() => setMyProductStatus({ path: { productId }, body: { status }, headers: headers() }) as Promise<Result<ProductStatusResult>>)
