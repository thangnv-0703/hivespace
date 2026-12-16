import enAuth from './en/auth.json'
import enCommon from './en/common.json'
import enHome from './en/home.json'
import enPassword from './en/password.json'
import enProduct from './en/product.json'
import enProfile from './en/profile.json'
import enSearch from './en/search.json'
import enShop from './en/shop.json'
import viAuth from './vi/auth.json'
import viCommon from './vi/common.json'
import viHome from './vi/home.json'
import viPassword from './vi/password.json'
import viProduct from './vi/product.json'
import viProfile from './vi/profile.json'
import viSearch from './vi/search.json'
import viShop from './vi/shop.json'

// Feature-namespaced JSON per locale (repo-structure §8); key parity is checked in CI (NFR-L10N-004).
export const messages = {
  vi: { ...viCommon, ...viAuth, ...viProfile, ...viPassword, ...viProduct, ...viHome, ...viSearch, ...viShop },
  en: { ...enCommon, ...enAuth, ...enProfile, ...enPassword, ...enProduct, ...enHome, ...enSearch, ...enShop },
}
