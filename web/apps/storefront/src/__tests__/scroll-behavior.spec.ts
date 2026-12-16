import { describe, expect, it } from 'vitest'
import type { RouteLocationNormalized } from 'vue-router'

import { scrollBehavior } from '../app/router'

const at = (path: string, query: Record<string, string> = {}) => ({ path, query }) as unknown as RouteLocationNormalized

describe('router scroll behaviour', () => {
  it('opens a new page at the top', () => {
    expect(scrollBehavior(at('/shops/abc'), at('/products/p1'), null)).toEqual({ top: 0 })
  })

  it('returns to the saved position on back and forward', () => {
    expect(scrollBehavior(at('/products/p1'), at('/shops/abc'), { left: 0, top: 640 })).toEqual({ left: 0, top: 640 })
  })

  it('keeps the position when only the query changes on the same page', () => {
    expect(scrollBehavior(at('/shops/abc', { sort: 'price-asc' }), at('/shops/abc'), null)).toBe(false)
  })
})
