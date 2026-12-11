import type { EventBadge } from '../catalog/eventPresentation'
import type { SupportedCurrency } from '../shared/money'

/** Event card data used across all event sections */
export interface Event {
  id: string
  title: string
  image: string
  price: number | null
  /**
   * Tiền tệ của giá `price`, lấy từ Catalog. Bắt buộc phải đi kèm `price`: nếu thiếu,
   * mọi thẻ giá rơi về VND và sẽ gắn nhãn sai cho sự kiện bán USD/EUR/GBP.
   */
  currency?: SupportedCurrency
  date: string
  /** ranking number overlapped on image (trending section) */
  rank?: number
  /** small tag shown on the image corner */
  badge?: string
  location?: string
  /** true = sự kiện đã kết thúc (Completed hoặc đã qua thời gian) → thẻ gắn nhãn "Đã kết thúc" */
  ended?: boolean
  statusBadges?: EventBadge[]
}

/** Large hero banner slide */
export interface HeroBanner {
  id: string
  image: string
  title: string
  date: string
  location: string
  statusBadges?: EventBadge[]
}

/** Featured artist / star row item */
export interface Star {
  id: string
  name: string
  image: string
  verified?: boolean
}

/** Vertical poster card (special events carousel) */
export interface SpecialEvent {
  id: string
  title: string
  image: string
  date: string
  statusBadges?: EventBadge[]
  /** when true, the card shows a big date range instead of an image */
  isCountdown?: boolean
}

/** Destination (city) card */
export interface Destination {
  id: string
  name: string
  image: string
}

/** Full-width promo banner content (Grab / HDBank / VIB) */
export interface PromoBannerData {
  id: string
  /** tailwind gradient / background classes */
  bgClass: string
  /** accent chip shown above title (e.g. brand logo text) */
  chip?: string
  title: string
  subtitle?: string
  ctaText?: string
  image: string
  imageAlt?: string
}
