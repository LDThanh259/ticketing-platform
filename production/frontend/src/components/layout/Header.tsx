import { useState } from 'react'
import type { FormEvent } from 'react'
import {
  CalendarCheck,
  ChevronDown,
  Gem,
  LogOut,
  Menu,
  Plus,
  Search,
  Ticket,
  User,
  UserCircle,
  X,
} from 'lucide-react'
import { navItems } from '../../data/mockData'

export interface HeaderNavItem {
  label: string
  route: string
  icon?: string
}

interface HeaderProps {
  /** app-level navigation (routes), e.g. Trang chủ / Sơ đồ ghế / Quản trị */
  navItems?: HeaderNavItem[]
  activeRoute?: string
  onNavigate?: (route: string) => void
  searchValue?: string
  onSearchChange?: (value: string) => void
  onSearch?: (value: string) => void
  onCreateEvent?: () => void
  onLogin?: () => void
  onLogout?: () => void
  isAuthenticated?: boolean
  currentUserName?: string
}

/**
 * Sticky dark-green header: logo, category nav, search + actions, mobile drawer.
 * Integrates with the hosting app through optional navigation/search callbacks.
 */
export default function Header({
  navItems: appNavItems = [],
  activeRoute,
  onNavigate,
  searchValue,
  onSearchChange,
  onSearch,
  onCreateEvent,
  onLogin,
  onLogout,
  isAuthenticated = false,
  currentUserName,
}: HeaderProps) {
  const [menuOpen, setMenuOpen] = useState(false)
  const [accountOpen, setAccountOpen] = useState(false)
  const [localSearch, setLocalSearch] = useState('')
  const isControlled = searchValue !== undefined
  const query = isControlled ? (searchValue ?? '') : localSearch
  const accountLabel = currentUserName?.trim() || 'Tài khoản'

  const setQuery = (value: string) => {
    if (!isControlled) setLocalSearch(value)
    onSearchChange?.(value)
  }

  const submitSearch = (e: FormEvent) => {
    e.preventDefault()
    onSearch?.(query)
  }

  const goToAccount = () => {
    setAccountOpen(false)
    onNavigate?.('admin')
  }

  const logout = () => {
    setAccountOpen(false)
    onLogout?.()
  }

  const appNav = (
    <ul className="flex items-center gap-0.5">
      {appNavItems.map((item) => (
        <li key={item.route}>
          <a
            href="#"
            onClick={(e) => {
              e.preventDefault()
              onNavigate?.(item.route)
            }}
            className={`flex items-center gap-1 whitespace-nowrap rounded-full px-3.5 py-1.5 text-sm font-medium transition ${
              activeRoute === item.route
                ? 'bg-brand font-bold text-black'
                : 'text-white/85 hover:bg-white/10 hover:text-white'
            }`}
          >
            {item.icon && <span aria-hidden>{item.icon}</span>}
            {item.label}
          </a>
        </li>
      ))}
    </ul>
  )

  return (
    <header className="sticky top-0 z-50 bg-gradient-to-b from-brand-header to-[#0a2a21] shadow-lg shadow-black/30">
      <div className="mx-auto max-w-page px-4">
        {/* -------- top bar -------- */}
        <div className="flex h-16 items-center justify-between gap-3">
          {/* logo */}
          <a
            href="#"
            onClick={(e) => {
              e.preventDefault()
              onNavigate?.('home')
            }}
            className="flex shrink-0 items-center gap-2"
          >
            <span className="grid h-9 w-9 place-items-center rounded-xl bg-gradient-to-br from-brand-deep to-blue-brand shadow-glow">
              <Ticket className="h-5 w-5 -rotate-45 text-white" />
            </span>
            <span className="text-2xl font-black tracking-tight text-white">
              ticketbox
            </span>
          </a>

          {/* search (desktop) */}
          <div className="hidden flex-1 justify-center px-4 lg:flex">
            <form onSubmit={submitSearch} className="relative w-full max-w-md">
              <Search className="pointer-events-none absolute left-4 top-1/2 h-4 w-4 -translate-y-1/2 text-white/60" />
              <input
                type="text"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Bạn tìm gì hôm nay?"
                className="w-full rounded-full border border-white/15 bg-white/10 py-2.5 pl-11 pr-4 text-sm text-white placeholder-white/50 outline-none transition focus:border-brand focus:bg-white/15"
              />
            </form>
          </div>

          {/* actions */}
          <div className="flex shrink-0 items-center gap-1.5 sm:gap-2">
            <button
              onClick={() => setMenuOpen(true)}
              className="grid h-9 w-9 place-items-center rounded-full text-white/85 transition hover:bg-white/10 lg:hidden"
              aria-label="Tìm kiếm"
            >
              <Search className="h-5 w-5" />
            </button>

            <a
              href="#"
              onClick={(e) => {
                e.preventDefault()
                onCreateEvent?.()
              }}
              className="hidden items-center gap-1.5 rounded-full bg-brand px-4 py-2 text-sm font-bold text-black transition hover:brightness-110 md:inline-flex"
            >
              <Plus className="h-4 w-4" strokeWidth={3} />
              Tạo sự kiện
            </a>

            <a
              href="#"
              title="Vé của tôi"
              onClick={(e) => {
                e.preventDefault()
                onNavigate?.('home')
              }}
              className="hidden h-9 w-9 place-items-center rounded-full text-white/85 transition hover:bg-white/10 sm:grid"
            >
              <Ticket className="h-5 w-5" />
            </a>

            <button
              onClick={() => {
                if (isAuthenticated) {
                  goToAccount()
                  return
                }
                onLogin?.()
              }}
              className="hidden h-9 items-center gap-1 rounded-full px-3 text-sm font-semibold text-white/90 transition hover:bg-white/10 sm:flex"
            >
              <User className="h-4 w-4" />
              {isAuthenticated ? accountLabel : 'Đăng nhập | Đăng ký'}
            </button>

            <button
              title="Tiếng Việt"
              className="hidden h-9 w-9 place-items-center rounded-full bg-white/10 text-base transition hover:bg-white/20 sm:grid"
            >
              🇻🇳
            </button>

            <div className="relative hidden sm:block">
              <button
                type="button"
                aria-label="Tài khoản"
                aria-expanded={accountOpen}
                onClick={() => {
                  if (!isAuthenticated) {
                    onLogin?.()
                    return
                  }
                  setAccountOpen((value) => !value)
                }}
                className="grid h-9 w-9 place-items-center rounded-full bg-gradient-to-br from-amber-400 to-orange-500 text-white transition hover:brightness-110"
              >
                <User className="h-4 w-4" />
              </button>

              {accountOpen && isAuthenticated && (
                <div className="absolute right-0 top-12 z-[70] w-56 overflow-hidden rounded-lg bg-white py-2 text-slate-700 shadow-2xl ring-1 ring-black/10">
                  <button
                    type="button"
                    className="flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition hover:bg-slate-50"
                    onClick={() => {
                      setAccountOpen(false)
                      onNavigate?.('home')
                    }}
                  >
                    <Ticket className="h-5 w-5 text-slate-600" />
                    Vé của tôi
                  </button>
                  <button
                    type="button"
                    className="flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition hover:bg-slate-50"
                    onClick={goToAccount}
                  >
                    <Gem className="h-5 w-5 text-slate-600" />
                    Thẻ thành viên
                  </button>
                  <button
                    type="button"
                    className="flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition hover:bg-slate-50"
                    onClick={() => {
                      setAccountOpen(false)
                      onNavigate?.('my-events')
                    }}
                  >
                    <CalendarCheck className="h-5 w-5 text-slate-600" />
                    Sự kiện của tôi
                  </button>
                  <button
                    type="button"
                    className="flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition hover:bg-slate-50"
                    onClick={goToAccount}
                  >
                    <UserCircle className="h-5 w-5 text-slate-600" />
                    Tài khoản của tôi
                  </button>
                  <button
                    type="button"
                    className="flex w-full items-center gap-3 px-4 py-3 text-left text-sm transition hover:bg-slate-50"
                    onClick={logout}
                  >
                    <LogOut className="h-5 w-5 text-slate-600" />
                    Đăng xuất
                  </button>
                </div>
              )}
            </div>

            <button
              aria-label="Menu"
              onClick={() => setMenuOpen((v) => !v)}
              className="grid h-9 w-9 place-items-center rounded-full text-white transition hover:bg-white/10 lg:hidden"
            >
              {menuOpen ? <X className="h-5 w-5" /> : <Menu className="h-5 w-5" />}
            </button>
          </div>
        </div>

        {/* -------- category nav (desktop) -------- */}
        <nav className="hidden border-t border-white/5 lg:block">
          <div className="flex items-center justify-between gap-2">
            <ul className="no-scrollbar flex items-center gap-1 overflow-x-auto py-2">
              {navItems.map((item) => (
                <li key={item.id}>
                  <a
                    href={item.href}
                    className="flex items-center gap-1 whitespace-nowrap rounded-full px-3.5 py-1.5 text-sm font-medium text-white/85 transition hover:bg-white/10 hover:text-white"
                  >
                    {item.label}
                    {item.hasDropdown && (
                      <ChevronDown className="h-3.5 w-3.5 text-white/50" />
                    )}
                  </a>
                </li>
              ))}
            </ul>
            {appNavItems.length > 0 && (
              <div className="hidden shrink-0 xl:block">{appNav}</div>
            )}
          </div>
        </nav>
      </div>

      {/* -------- mobile drawer -------- */}
      {menuOpen && (
        <div className="border-t border-white/10 bg-[#0a2a21] lg:hidden">
          <div className="mx-auto max-w-page space-y-4 px-4 py-4">
            {appNavItems.length > 0 && (
              <div className="flex flex-wrap gap-1">{appNav}</div>
            )}
            <form onSubmit={submitSearch} className="relative block">
              <Search className="pointer-events-none absolute left-4 top-1/2 h-4 w-4 -translate-y-1/2 text-white/60" />
              <input
                type="text"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Bạn tìm gì hôm nay?"
                className="w-full rounded-full border border-white/15 bg-white/10 py-2.5 pl-11 pr-4 text-sm text-white placeholder-white/50 outline-none focus:border-brand"
              />
            </form>
            <ul className="grid grid-cols-2 gap-1">
              {navItems.map((item) => (
                <li key={item.id}>
                  <a
                    href={item.href}
                    onClick={() => setMenuOpen(false)}
                    className="flex items-center gap-1 rounded-lg px-3 py-2.5 text-sm font-medium text-white/85 transition hover:bg-white/10"
                  >
                    {item.label}
                    {item.hasDropdown && (
                      <ChevronDown className="h-3.5 w-3.5 text-white/50" />
                    )}
                  </a>
                </li>
              ))}
            </ul>
            <div className="flex flex-wrap items-center gap-2 pt-1">
              <a
                href="#"
                onClick={(e) => {
                  e.preventDefault()
                  onCreateEvent?.()
                  setMenuOpen(false)
                }}
                className="inline-flex items-center gap-1.5 rounded-full bg-brand px-4 py-2 text-sm font-bold text-black"
              >
                <Plus className="h-4 w-4" strokeWidth={3} />
                Tạo sự kiện
              </a>
              <button
                onClick={() => {
                  if (isAuthenticated) {
                    goToAccount()
                  } else {
                    onLogin?.()
                  }
                  setMenuOpen(false)
                }}
                className="inline-flex items-center gap-1.5 rounded-full border border-white/15 px-4 py-2 text-sm font-semibold text-white"
              >
                <User className="h-4 w-4" />
                {isAuthenticated ? accountLabel : 'Đăng nhập | Đăng ký'}
              </button>
              {isAuthenticated && (
                <button
                  onClick={() => {
                    logout()
                    setMenuOpen(false)
                  }}
                  className="inline-flex items-center gap-1.5 rounded-full border border-white/15 px-4 py-2 text-sm font-semibold text-white"
                >
                  <LogOut className="h-4 w-4" />
                  Đăng xuất
                </button>
              )}
            </div>
          </div>
        </div>
      )}
    </header>
  )
}
