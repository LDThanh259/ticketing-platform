import type { ReactNode } from 'react'
import { ChevronRight } from 'lucide-react'
import { Link } from 'react-router-dom'

interface SectionHeaderProps {
  /** section title, may include a leading icon element */
  title: ReactNode
  showMore?: boolean
  /** optional tabs (e.g. "Cuối tuần này" / "Tháng này") */
  tabs?: string[]
  activeTab?: string
  onTabChange?: (tab: string) => void
  moreHref?: string
  className?: string
}

/** Section title row with optional "Xem thêm >" link or tab switcher */
export default function SectionHeader({
  title,
  showMore = true,
  tabs,
  activeTab,
  onTabChange,
  moreHref = '/catalog',
  className = '',
}: SectionHeaderProps) {
  return (
    <div className={`mb-5 flex items-center justify-between gap-3 ${className}`}>
      <div className="flex items-center gap-3">
        <h2 className="text-xl font-extrabold text-white sm:text-2xl">
          {title}
        </h2>
        {tabs && (
          <div className="flex items-center gap-1 rounded-full bg-base-card p-1">
            {tabs.map((tab) => (
              <button
                key={tab}
                onClick={() => onTabChange?.(tab)}
                className={`rounded-full px-3.5 py-1.5 text-xs font-semibold transition sm:text-sm ${
                  activeTab === tab
                    ? 'bg-brand text-black'
                    : 'text-muted hover:text-white'
                }`}
              >
                {tab}
              </button>
            ))}
          </div>
        )}
      </div>
      {showMore && (
        <Link
          to={moreHref}
          className="flex shrink-0 items-center gap-0.5 text-sm font-semibold text-muted transition hover:text-brand"
        >
          Xem thêm
          <ChevronRight className="h-4 w-4" />
        </Link>
      )}
    </div>
  )
}
