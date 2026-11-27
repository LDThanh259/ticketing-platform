import { Mail, Phone } from 'lucide-react'
import { Link } from 'react-router-dom'

const linkClass = 'inline-flex min-h-11 items-center text-sm text-muted transition hover:text-brand focus-visible:outline focus-visible:outline-2 focus-visible:outline-brand'

export default function Footer() {
  return (
    <footer className="border-t border-white/10 bg-base-light">
      <div className="mx-auto flex max-w-page flex-col gap-5 px-4 py-6 lg:flex-row lg:items-center lg:justify-between">
        <div>
          <Link to="/" className="inline-flex min-h-11 items-center text-xl font-extrabold text-brand focus-visible:outline focus-visible:outline-2 focus-visible:outline-brand">Ticketbox</Link>
          <p className="text-xs text-muted">Khám phá sự kiện · Lưu giữ trải nghiệm</p>
        </div>
        <nav aria-label="Liên kết cuối trang" className="flex flex-wrap gap-x-6 gap-y-1">
          <Link to="/catalog" className={linkClass}>Khám phá sự kiện</Link>
          <Link to="/account/tickets" className={linkClass}>Ví vé của tôi</Link>
          <Link to="/terms" className={linkClass}>Điều khoản mua vé</Link>
        </nav>
        <div className="flex flex-wrap gap-x-5 gap-y-1 lg:flex-col lg:gap-0">
          <a href="tel:19006408" className={`${linkClass} gap-2`}><Phone aria-hidden="true" className="h-4 w-4 shrink-0" />1900.6408</a>
          <a href="mailto:support@ticketbox.vn" className={`${linkClass} gap-2 break-all`}><Mail aria-hidden="true" className="h-4 w-4 shrink-0" />support@ticketbox.vn</a>
        </div>
      </div>
      <div className="border-t border-white/5">
        <p className="mx-auto max-w-page px-4 py-3 text-xs text-muted">© Công ty TNHH Ticketbox · Mã số doanh nghiệp: 0313258555</p>
      </div>
    </footer>
  )
}
