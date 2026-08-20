import { ArrowRight } from 'lucide-react'

interface PromoBannerProps {
  /** tailwind gradient / background classes */
  bgClass: string
  chip?: string
  title: string
  subtitle?: string
  ctaText?: string
  image: string
  imageAlt?: string
  /** use dark text (for light backgrounds like HDBank) */
  darkText?: boolean
}

/**
 * Full-width reusable promo banner used for Grab / HDBank / VIB.
 * Only the background gradient and content differ.
 */
export default function PromoBanner({
  bgClass,
  chip,
  title,
  subtitle,
  ctaText,
  image,
  imageAlt = '',
  darkText = false,
}: PromoBannerProps) {
  const text = darkText ? 'text-[#3a2a00]' : 'text-white'
  const subText = darkText ? 'text-[#5c4400]' : 'text-white/80'
  const ctaCls = darkText
    ? 'bg-[#3a2a00] text-white hover:bg-[#241a00]'
    : 'bg-white text-black hover:bg-brand'

  return (
    <section className="mx-auto w-full max-w-page px-4">
      <div
        className={`relative flex flex-col-reverse items-center gap-6 overflow-hidden rounded-3xl px-7 py-8 sm:px-10 sm:py-10 md:flex-row md:justify-between md:py-8 ${bgClass}`}
      >
        {/* soft glow blob */}
        <div
          aria-hidden
          className="pointer-events-none absolute -left-20 -top-24 h-64 w-64 rounded-full bg-white/10 blur-3xl"
        />

        <div className={`relative z-10 max-w-xl ${text}`}>
          {chip && (
            <p
              className={`mb-3 text-xs font-bold uppercase tracking-widest ${
                darkText ? 'text-[#7a5600]' : 'text-brand'
              }`}
            >
              {chip}
            </p>
          )}
          <h3 className="text-2xl font-black leading-tight sm:text-4xl">
            {title}
          </h3>
          {subtitle && (
            <p className={`mt-2 text-base font-medium sm:text-lg ${subText}`}>
              {subtitle}
            </p>
          )}
          {ctaText && (
            <button
              className={`mt-5 inline-flex items-center gap-2 rounded-full px-5 py-2.5 text-sm font-bold shadow-lg transition ${ctaCls}`}
            >
              {ctaText}
              <ArrowRight className="h-4 w-4" />
            </button>
          )}
        </div>

        <img
          src={image}
          alt={imageAlt}
          loading="lazy"
          className="relative z-10 h-40 w-64 rounded-2xl object-cover shadow-2xl sm:h-48 sm:w-80"
        />
      </div>
    </section>
  )
}
