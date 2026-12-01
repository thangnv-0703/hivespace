import { DashboardPage } from '@/features/dashboard'
import { ProductEditorPage, ProductListPage } from '@/features/products'
import { PickupPayoutPage, ShopProfilePage } from '@/features/settings'
import { RegisterShopPage } from '@/features/shop'
import NotFoundPage from '@/shared/pages/NotFoundPage.vue'
import { createRouter, createWebHistory } from 'vue-router'

import { createSellerGuard } from './guards'

// History base comes from vite `base` ('/', the seller host's root since ADR-0027).
export const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),
  routes: [
    { path: '/', name: 'dashboard', component: DashboardPage },
    // Settings group (ui-design U-11); `/settings` kept for FEAT-009 links and bookmarks.
    { path: '/settings', redirect: '/settings/profile' },
    { path: '/settings/profile', name: 'settings-profile', component: ShopProfilePage },
    { path: '/settings/pickup-payout', name: 'settings-pickup-payout', component: PickupPayoutPage },
    // SCR-SEL-003 (FEAT-013).
    { path: '/products', name: 'product-list', component: ProductListPage },
    // SCR-SEL-004 create mode (FEAT-012); the sidebar's "Add new product" already points here.
    { path: '/products/new', name: 'product-new', component: ProductEditorPage },
    // SCR-SEL-004 edit mode (FEAT-013).
    { path: '/products/:productId', name: 'product-edit', component: ProductEditorPage },
    // Outside the sidebar shell, on AuthLayout (ui-design U-1); `onboarding` is read by App.vue.
    { path: '/register-shop', name: 'register-shop', component: RegisterShopPage, meta: { onboarding: true } },
    { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundPage },
  ],
})

router.beforeEach(createSellerGuard())
