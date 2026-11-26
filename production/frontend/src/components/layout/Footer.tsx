import {
  BadgeCheck,
  Mail,
  MapPin,
  Phone,
  ShieldCheck,
} from 'lucide-react'
import type { ReactNode } from 'react'

/* Inline brand glyphs not available in lucide */
const FacebookIcon = () => (
  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4" aria-hidden>
    <path d="M18 2h-3a5 5 0 0 0-5 5v3H7v4h3v8h4v-8h3l1-4h-4V7a1 1 0 0 1 1-1h3z" />
  </svg>
)

const InstagramIcon = () => (
  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4" aria-hidden>
    <rect x="2" y="2" width="20" height="20" rx="5" ry="5" />
    <path d="M16 11.37A4 4 0 1 1 12.63 8 4 4 0 0 1 16 11.37z" />
    <line x1="17.5" y1="6.5" x2="17.51" y2="6.5" />
  </svg>
)

const LinkedInIcon = () => (
  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" className="h-4 w-4" aria-hidden>
    <path d="M16 8a6 6 0 0 1 6 6v7h-4v-7a2 2 0 0 0-2-2 2 2 0 0 0-2 2v7h-4V8h4v1.5A5.98 5.98 0 0 1 16 8z" />
    <rect x="2" y="9" width="4" height="12" />
    <circle cx="4" cy="4" r="2" />
  </svg>
)
const TikTokIcon = () => (
  <svg viewBox="0 0 24 24" fill="currentColor" className="h-4 w-4" aria-hidden>
    <path d="M19.59 6.69a4.83 4.83 0 0 1-3.77-4.25V2h-3.45v13.67a2.89 2.89 0 0 1-5.2 1.74 2.89 2.89 0 0 1 2.31-4.64 2.93 2.93 0 0 1 .88.13V9.4a6.84 6.84 0 0 0-1-.05A6.33 6.33 0 0 0 5 20.1a6.34 6.34 0 0 0 10.86-4.43v-7a8.16 8.16 0 0 0 4.77 1.52v-3.4a4.85 4.85 0 0 1-1-.1z" />
  </svg>
)

const ThreadsIcon = () => (
  <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" className="h-4 w-4" aria-hidden>
    <path d="M19.25 8.505c-1.577-5.768-4.882-5.925-5.977-5.767-1.315.167-2.65 1.045-3.78 2.594C8.3 7.02 7.65 9.16 7.42 11.67c-.31 3.07.42 5.908 2.013 7.33 1.232 1.1 2.72 1.5 4.2 1.13 1.82-.455 3.13-2.2 3.53-4.71.23-1.45.09-2.95-.4-4.31-.33-.92-.84-1.73-1.5-2.4" />
    <circle cx="13.5" cy="12.3" r="2.6" />
  </svg>
)

const socials: { label: string; icon: ReactNode }[] = [
  { label: 'Facebook', icon: <FacebookIcon /> },
  { label: 'Instagram', icon: <InstagramIcon /> },
  { label: 'TikTok', icon: <TikTokIcon /> },
  { label: 'Threads', icon: <ThreadsIcon /> },
  { label: 'LinkedIn', icon: <LinkedInIcon /> },
]

const customerLinks = [
  'Điều khoản sử dụng',
  'Chính sách bảo mật',
  'Chính sách đổi trả & hoàn tiền',
  'Hướng dẫn mua vé',
  'Câu hỏi thường gặp',
]

const organizerLinks = [
  'Quy chế hoạt động',
  'Giải quyết khiếu nại',
  'Chính sách đăng bán sự kiện',
  'Liên hệ hợp tác B2B',
]

const companyLinks = ['Giới thiệu', 'Tuyển dụng', 'Tin tức', 'Blog']

function Column({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div>
      <h4 className="mb-3 text-sm font-bold uppercase tracking-wider text-white">
        {title}
      </h4>
      <ul className="space-y-2.5">{children}</ul>
    </div>
  )
}

function TextLink({ children }: { children: ReactNode }) {
  return (
    <li>
      <a href="#" className="text-sm text-muted transition hover:text-brand">
        {children}
      </a>
    </li>
  )
}

function StoreButton({ label }: { label: string }) {
  return (
    <a
      href="#"
      className="flex items-center gap-2 rounded-lg border border-white/15 bg-white/5 px-3 py-2 transition hover:border-brand hover:bg-white/10"
    >
      <svg viewBox="0 0 24 24" className="h-5 w-5 fill-white" aria-hidden>
        <path d="M17.05 20.28c-.98.95-2.05.8-3.08.35-1.09-.46-2.09-.48-3.24 0-1.44.62-2.2.44-3.06-.35C2.79 15.25 3.51 7.59 9.05 7.31c1.35.07 2.29.74 3.08.8 1.18-.24 2.31-.93 3.57-.84 1.51.12 2.65.72 3.4 1.8-3.12 1.87-2.38 5.98.48 7.13-.57 1.5-1.31 2.99-2.53 4.08zM12.03 7.25c-.15-2.23 1.66-4.07 3.74-4.25.29 2.58-2.34 4.5-3.74 4.25z" />
      </svg>
      <span className="text-left leading-tight">
        <span className="block text-[10px] uppercase text-white/60">
          {label.startsWith('CH') ? 'Tải trên' : 'Get it on'}
        </span>
        <span className="block text-xs font-semibold text-white">
          {label.startsWith('CH') ? 'Google Play' : label}
        </span>
      </span>
    </a>
  )
}

function AppStoreButton() {
  return (
    <a
      href="#"
      className="flex items-center gap-2 rounded-lg border border-white/15 bg-white/5 px-3 py-2 transition hover:border-brand hover:bg-white/10"
    >
      <svg viewBox="0 0 24 24" className="h-5 w-5 fill-white" aria-hidden>
        <path d="M18.71 19.5c-.83 1.24-1.71 2.45-3.05 2.47-1.34.03-1.77-.79-3.29-.79-1.53 0-2 .77-3.27.82-1.31.05-2.3-1.32-3.14-2.53C4.25 17 2.94 12.45 4.7 9.39c.87-1.52 2.43-2.48 4.12-2.51 1.28-.02 2.5.87 3.29.87.78 0 2.26-1.07 3.81-.91.65.03 2.47.26 3.64 1.98-.09.06-2.17 1.28-2.15 3.81.03 3.02 2.65 4.03 2.68 4.04-.03.07-.42 1.44-1.38 2.83zM13 3.5c.73-.83 1.94-1.46 2.94-1.5.13 1.17-.34 2.35-1.04 3.19-.69.85-1.83 1.51-2.95 1.42-.15-1.15.41-2.35 1.05-3.11z" />
      </svg>
      <span className="text-left leading-tight">
        <span className="block text-[10px] uppercase text-white/60">Tải trên</span>
        <span className="block text-xs font-semibold text-white">App Store</span>
      </span>
    </a>
  )
}

export default function Footer() {
  return (
    <footer className="border-t border-white/5 bg-base-light">
      <div className="mx-auto max-w-page px-4 py-12">
        {/* -------- top columns -------- */}
        <div className="grid grid-cols-2 gap-8 md:grid-cols-3 lg:grid-cols-6">
          <Column title="Hotline">
            <li>
              <a
                href="tel:19006408"
                className="flex items-center gap-2 text-sm font-semibold text-white transition hover:text-brand"
              >
                <Phone className="h-4 w-4 text-brand" />
                1900.6408
              </a>
            </li>
          </Column>
          <Column title="Email">
            <li>
              <a
                href="mailto:support@ticketbox.vn"
                className="flex min-w-0 items-start gap-2 text-sm font-semibold text-white transition hover:text-brand"
              >
                <Mail className="mt-0.5 h-4 w-4 shrink-0 text-brand" />
                <span className="min-w-0 [overflow-wrap:anywhere]">support@ticketbox.vn</span>
              </a>
            </li>
          </Column>
          <Column title="Văn phòng chính">
            <li className="flex items-start gap-2 text-sm text-muted">
              <MapPin className="mt-0.5 h-4 w-4 shrink-0 text-brand" />
              <span>
                Tầng 8, Tòa nhà Comatce Tower, 61 Nguyễn Cơ Thạch, Khu đô thị
                Sala, TP. Thủ Đức, TPHCM
              </span>
            </li>
          </Column>
          <Column title="Dành cho Khách hàng">
            {customerLinks.map((l) => (
              <TextLink key={l}>{l}</TextLink>
            ))}
          </Column>
          <Column title="Dành cho Ban Tổ Chức">
            {organizerLinks.map((l) => (
              <TextLink key={l}>{l}</TextLink>
            ))}
          </Column>
          <Column title="Về công ty chúng tôi">
            {companyLinks.map((l) => (
              <TextLink key={l}>{l}</TextLink>
            ))}
          </Column>
        </div>

        {/* -------- apps + socials -------- */}
        <div className="mt-10 flex flex-col gap-8 border-t border-white/5 pt-8 lg:flex-row lg:items-start lg:justify-between">
          <div className="flex flex-wrap gap-8">
            <div>
              <h4 className="mb-3 text-sm font-bold text-white">
                Ứng dụng Ticketbox
              </h4>
              <div className="flex gap-2">
                <StoreButton label="Google Play" />
                <AppStoreButton />
              </div>
            </div>
            <div>
              <h4 className="mb-3 text-sm font-bold text-white">
                Check-in (dành cho Ban Tổ Chức)
              </h4>
              <div className="flex gap-2">
                <StoreButton label="Google Play" />
                <AppStoreButton />
              </div>
            </div>
          </div>

          <div>
            <h4 className="mb-3 text-sm font-bold text-white">Follow us</h4>
            <div className="flex gap-2">
              {socials.map((s) => (
                <a
                  key={s.label}
                  href="#"
                  aria-label={s.label}
                  title={s.label}
                  className="grid h-9 w-9 place-items-center rounded-full border border-white/10 bg-white/5 text-white/80 transition hover:border-brand hover:bg-brand hover:text-black"
                >
                  {s.icon}
                </a>
              ))}
            </div>
          </div>
        </div>

        {/* -------- language -------- */}
        <div className="mt-8 flex items-center gap-2 border-t border-white/5 pt-6">
          <span className="mr-1 text-sm text-muted">Ngôn ngữ:</span>
          <button className="flex items-center gap-1.5 rounded-full border border-brand/40 bg-brand/10 px-3 py-1.5 text-sm font-semibold text-brand">
            <span>🇻🇳</span> Tiếng Việt
          </button>
          <button className="flex items-center gap-1.5 rounded-full border border-white/10 px-3 py-1.5 text-sm font-medium text-muted transition hover:text-white">
            <span>🇬🇧</span> English
          </button>
        </div>

        {/* -------- bottom bar -------- */}
        <div className="mt-8 flex flex-col gap-3 border-t border-white/5 pt-6 text-xs text-muted md:flex-row md:items-center md:justify-between">
          <p>
            © Công ty TNHH Ticketbox. Mã số doanh nghiệp: 0313258555 (đăng ký
            lần đầu ngày 20/03/2015 tại Sở KHĐT TP.HCM).
          </p>
          <div className="flex flex-wrap items-center gap-2">
            <span className="inline-flex items-center gap-1 rounded-md border border-white/10 bg-white/5 px-2.5 py-1.5 font-medium text-white/80">
              <BadgeCheck className="h-3.5 w-3.5 text-brand" />
              Đã đăng ký Bộ Công Thương
            </span>
            <span className="inline-flex items-center gap-1 rounded-md border border-white/10 bg-white/5 px-2.5 py-1.5 font-medium text-white/80">
              <ShieldCheck className="h-3.5 w-3.5 text-brand" />
              Đã cấp phép
            </span>
          </div>
        </div>
      </div>
    </footer>
  )
}
