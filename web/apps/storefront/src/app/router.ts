import { ProductPage } from '@/features/catalog'
import { CodeEntryPage, CodeRequestPage, RegisterPage, SignInPage, VerifyEmailPage } from '@/features/auth'
import { ChangePasswordPage, ProfilePage } from '@/features/profile'
import { SearchResultsPage } from '@/features/search'
import NotFoundPage from '@/shared/pages/NotFoundPage.vue'
import { createRouter, createWebHistory, type RouterScrollBehavior } from 'vue-router'

import { createAuthGuard } from './guards'
import HomeRoute from './HomeRoute.vue'
import ShopRoute from './ShopRoute.vue'

declare module 'vue-router' {
  interface RouteMeta {
    /** Full-screen pages (auth) are rendered without the storefront header (ui-design "Shared frame"). */
    fullscreen?: boolean
    /** Needs a signed-in user; otherwise the browser is sent to the gateway sign-in and returns here. */
    requiresAuth?: boolean
  }
}

/**
 * A new page opens at the top; back/forward returns to where the user was.
 * A query-only change on the same page (sort, filters) keeps the position.
 */
export const scrollBehavior: RouterScrollBehavior = (to, from, savedPosition) => {
  if (savedPosition) return savedPosition
  if (to.path !== from.path) return { top: 0 }
  return false
}

export const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),
  scrollBehavior,
  routes: [
    { path: '/', name: 'home', component: HomeRoute },
    { path: '/search', name: 'search', component: SearchResultsPage },
    { path: '/categories/:categoryId', name: 'category', component: SearchResultsPage },
    { path: '/products/:productId', name: 'product', component: ProductPage },
    { path: '/shops/:shopId', name: 'shop', component: ShopRoute },
    { path: '/signin', name: 'signin', component: SignInPage, meta: { fullscreen: true } },
    { path: '/signin/code', name: 'signin-code', component: CodeRequestPage, meta: { fullscreen: true } },
    { path: '/signin/code/enter', name: 'signin-code-enter', component: CodeEntryPage, meta: { fullscreen: true } },
    { path: '/register', name: 'register', component: RegisterPage, meta: { fullscreen: true } },
    { path: '/verify-email', name: 'verify-email', component: VerifyEmailPage, meta: { fullscreen: true } },
    { path: '/profile', name: 'profile', component: ProfilePage, meta: { requiresAuth: true } },
    { path: '/profile/password', name: 'change-password', component: ChangePasswordPage, meta: { requiresAuth: true } },
    { path: '/:pathMatch(.*)*', name: 'not-found', component: NotFoundPage },
  ],
})

router.beforeEach(createAuthGuard())
