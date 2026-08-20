import type { ReactNode } from 'react'

interface BadgeProps {
  children: ReactNode
  className?: string
}

/** Small pill tag shown on event images / section headers */
export default function Badge({ children, className = '' }: BadgeProps) {
  return (
    <span
      className={`inline-flex items-center rounded-full bg-brand-deep/90 px-2.5 py-1 text-[11px] font-semibold text-white backdrop-blur-sm ${className}`}
    >
      {children}
    </span>
  )
}
