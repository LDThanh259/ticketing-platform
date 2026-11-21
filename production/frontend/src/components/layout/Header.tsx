import { useCallback, useEffect, useRef, useState } from 'react'
import type { FormEvent, MouseEvent } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import {
  CalendarCheck,
  ChevronLeft,
  ChevronRight,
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
import { catalogApi } from '../../shared/catalogApi'
import { EVENT_CATEGORIES, type EventCategory } from '../../shared/eventCategories'
import { useAuth } from '../../shared/auth'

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
 * Uses react-router's useNavigate/useLocation directly so every navigation is
 * reflected in the URL (deep-linkable, back/forward works, reload keeps page).
 */
export default function Header({
  navItems: appNavItems = [],
  activeRoute: _activeRoute,
  onNavigate: _onNavigate,
  searchValue,
  onSearchChange: _onSearchChange,
  onSearch: _onSearch,
  onCreateEvent: _onCreateEvent,
  onLogin: _onLogin,
  onLogout: _onLogout,
  isAuthenticated: _isAuthenticated,
  currentUserName: _currentUserName,
}: HeaderProps) {
  const [menuOpen, setMenuOpen] = useState(false)
  const [accountOpen, setAccountOpen] = useState(false)
  const [localSearch, setLocalSearch] = useState('')
  // Danh mục do BE quản lý (GET /api/catalog/categories). Giữ danh sách mặc định
  // khi gọi API lỗi để menu không biến mất.
  const [categories, setCategories] = useState<EventCategory[]>(() => [...EVENT_CATEGORIES])
  const navigate = useNavigate()
  const location = useLocation()
  const { isAuthenticated, logout, session } = useAuth()

  useEffect(() => {
    const controller = new AbortController()
    // BE lỗi/rỗng: giữ EVENT_CATEGORIES làm fallback để menu không biến mất.
    catalogApi
      .getCategories(controller.signal)
      .then((items) => {
        if (!controller.signal.aborted && items.length > 0) setCategories(items)
      })
      .catch(() => {})
    return () => controller.abort()
  }, [])

  const categoryHref = (slug: string) => `/catalog?category=${encodeURIComponent(slug)}`

  // Hàng danh mục cuộn ngang: hiện nút ‹ › khi (và chỉ khi) nội dung tràn.
  const categoryRowRef = useRef<HTMLUListElement | null>(null)
  const [canScrollPrev, setCanScrollPrev] = useState(false)
  const [canScrollNext, setCanScrollNext] = useState(false)

  const syncCategoryScroll = useCallback(() => {
    const row = categoryRowRef.current
    if (!row) return
    setCanScrollPrev(row.scrollLeft > 1)
    setCanScrollNext(row.scrollLeft + row.clientWidth < row.scrollWidth - 1)
  }, [])

  useEffect(() => {
    const row = categoryRowRef.current
    if (!row) return
    syncCategoryScroll()
    row.addEventListener('scroll', syncCategoryScroll, { passive: true })
    // Danh sách tải xong hoặc đổi breakpoint → đo lại.
    const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(syncCategoryScroll)
    observer?.observe(row)
    return () => {
      row.removeEventListener('scroll', syncCategoryScroll)
      observer?.disconnect()
    }
  }, [syncCategoryScroll, categories])

  const scrollCategories = (direction: -1 | 1) => {
    const row = categoryRowRef.current
    if (!row) return
    row.scrollBy({ left: direction * Math.max(row.clientWidth * 0.8, 160), behavior: 'smooth' })
  }

  const currentRoute = location.pathname
  const isCatalog = currentRoute === '/catalog'
  const isAccountPage = currentRoute.startsWith('/account')
  const isControlled = searchValue !== undefined
  useEffect(() => {
    if (!isControlled && isCatalog) setLocalSearch(new URLSearchParams(location.search).get('q') ?? '')
  }, [isCatalog, isControlled, location.search])
  const query = isControlled ? (searchValue ?? '') : localSearch
  const [updatedAccountName, setUpdatedAccountName] = useState('')
  useEffect(() => {
    setUpdatedAccountName('')
    const onProfileUpdated = (event: Event) => {
      const name = (event as CustomEvent<{ displayName?: string | null }>).detail?.displayName?.trim()
      if (name) setUpdatedAccountName(name)
    }
    window.addEventListener('ticketing:account-profile-updated', onProfileUpdated)
    return () => window.removeEventListener('ticketing:account-profile-updated', onProfileUpdated)
  }, [session?.subject])
  const sessionName = updatedAccountName || session?.userName?.trim()
  const accountLabel = sessionName && !/^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(sessionName)
    ? sessionName
    : 'Tài khoản'

  const setQuery = (value: string) => {
    if (!isControlled) setLocalSearch(value)
  }

  const submitSearch = (e: FormEvent) => {
    e.preventDefault()
    const q = query.trim()
    // Keep searches deep-linkable; the catalog owns its query on this route.
    const destination = isCatalog ? '/catalog' : '/'
    navigate(q ? `${destination}?q=${encodeURIComponent(q)}` : destination)
  }

  const goToAccount = () => {
    setAccountOpen(false)
    navigate('/account/security')
  }

  /**
   * Category items are catalog deep links (`/catalog?category=<slug>`), so keep
   * them client-side and let the catalog own the filter. Non-route hrefs (`#`)
   * keep their native behavior.
   */
  const followNavItem = (e: MouseEvent<HTMLAnchorElement>, href: string) => {
    if (!href.startsWith('/')) return
    e.preventDefault()
    navigate(href)
  }

  const handleLogout = () => {
    setAccountOpen(false)
    void logout().then((success) => { if (success) navigate('/') })
  }

  const appNav = (
    <ul className="flex items-center gap-0.5">
      {appNavItems.map((item) => {
        const active = currentRoute === item.route || (item.route !== '/' && currentRoute.startsWith(item.route))
        return (
          <li key={item.route}>
            <a
              href={item.route}
              onClick={(e) => {
                e.preventDefault()
                navigate(item.route)
                setMenuOpen(false)
              }}
              className={`flex items-center gap-1 whitespace-nowrap rounded-full px-3.5 py-1.5 text-sm font-medium transition ${
                active
                  ? 'bg-brand font-bold text-black'
                  : 'text-white/85 hover:bg-white/10 hover:text-white'
              }`}
            >
              {item.icon && <span aria-hidden>{item.icon}</span>}
              {item.label}
            </a>
          </li>
        )
      })}
    </ul>
  )

  return (
    <header className="sticky top-0 z-50 bg-gradient-to-b from-brand-header to-brand-dim shadow-lg shadow-black/20">
      <div className="mx-auto max-w-page px-4">
        {/* -------- top bar -------- */}
        <div className={`flex items-center justify-between gap-3 ${isCatalog ? 'h-[72px]' : 'h-16'}`}>
          {/* logo */}
          <a
            href="/"
            onClick={(e) => {
              e.preventDefault()
              navigate('/')
              setMenuOpen(false)
            }}
            className="flex shrink-0 items-center gap-2"
          >
            <span className={`grid h-9 w-9 place-items-center rounded-xl bg-gradient-to-br from-brand-deep to-blue-brand shadow-glow ${isCatalog ? 'hidden' : ''}`}>
              <Ticket className="h-5 w-5 -rotate-45 text-white" />
            </span>
            <span className={`font-black tracking-tight text-white ${isCatalog ? 'text-[30px] tracking-[-0.06em]' : 'text-2xl'}`}>
              ticketbox
            </span>
          </a>

          {/* search (desktop) */}
          <div className="hidden flex-1 justify-center px-4 lg:flex">
            <form onSubmit={submitSearch} className={`relative w-full ${isCatalog ? 'max-w-xl' : 'max-w-md'}`}>
              <Search className={`pointer-events-none absolute left-4 top-1/2 h-4 w-4 -translate-y-1/2 ${isCatalog ? 'text-slate-500' : 'text-white/60'}`} />
              <input
                type="text"
                aria-label="Tìm kiếm sự kiện"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Bạn tìm gì hôm nay?"
                className={`w-full py-2.5 pl-11 text-sm outline-none transition focus:ring-2 focus:ring-white/50 ${isCatalog ? 'rounded-xl bg-white pr-24 text-slate-800 placeholder:text-slate-500' : 'rounded-full border border-white/15 bg-white/10 pr-4 text-white placeholder-white/50 focus:border-brand focus:bg-white/15'}`}
              />
              {isCatalog && <button type="submit" className="absolute inset-y-0 right-0 rounded-r-xl border-l border-slate-200 px-4 text-sm font-semibold text-slate-700 transition hover:bg-slate-50">Tìm kiếm</button>}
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
              href="/create"
              onClick={(e) => {
                e.preventDefault()
                navigate('/create')
              }}
              className={`hidden items-center gap-1.5 rounded-full px-4 py-2 text-sm font-bold transition md:inline-flex ${isCatalog ? 'border border-white/70 bg-white/5 text-white hover:bg-white/15' : 'bg-brand text-black hover:brightness-110'}`}
            >
              <Plus className="h-4 w-4" strokeWidth={3} />
              Tạo sự kiện
            </a>

            <a
              href="/my-tickets"
              title="Vé của tôi"
              onClick={(e) => {
                e.preventDefault()
                navigate('/my-tickets')
              }}
              className={`hidden h-9 place-items-center rounded-full text-white/90 transition hover:bg-white/10 sm:flex ${isCatalog ? 'w-auto gap-2 px-2 text-sm font-semibold' : 'w-9'}`}
            >
              <Ticket className="h-5 w-5" />
              {isCatalog && <span>Vé của tôi</span>}
            </a>

            <button
              onClick={() => {
                if (isAuthenticated) {
                  goToAccount()
                  return
                }
                navigate('/auth')
              }}
              className="hidden h-9 items-center gap-1 rounded-full px-3 text-sm font-semibold text-white/90 transition hover:bg-white/10 sm:flex"
            >
              <User className="h-4 w-4" />
              {isCatalog ? 'Tài khoản' : isAuthenticated ? accountLabel : 'Đăng nhập | Đăng ký'}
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
                    navigate('/auth')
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
                      navigate('/my-tickets')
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
                      navigate('/my-events')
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
                    onClick={handleLogout}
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
        <nav className={`hidden border-t border-white/5 lg:block ${isCatalog || isAccountPage ? '!hidden' : ''}`}>
          <div className="flex items-center justify-between gap-2">
            {canScrollPrev && (
              <button
                type="button"
                aria-label="Danh mục trước"
                onClick={() => scrollCategories(-1)}
                className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-white/10 text-white transition hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand"
              >
                <ChevronLeft aria-hidden="true" className="h-4 w-4" />
              </button>
            )}
            <ul
              ref={categoryRowRef}
              aria-label="Danh mục sự kiện"
              tabIndex={0}
              className="nav-scroll flex min-w-0 flex-1 items-center gap-1 overflow-x-auto py-2 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-brand"
            >
              {categories.map((category) => {
                const href = categoryHref(category.slug)
                return (
                  <li key={category.slug}>
                    <a
                      href={href}
                      onClick={(e) => followNavItem(e, href)}
                      className="flex items-center gap-1 whitespace-nowrap rounded-full px-3.5 py-1.5 text-sm font-medium text-white/85 transition hover:bg-white/10 hover:text-white"
                    >
                      {category.name}
                    </a>
                  </li>
                )
              })}
            </ul>
            {canScrollNext && (
              <button
                type="button"
                aria-label="Danh mục tiếp theo"
                onClick={() => scrollCategories(1)}
                className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-white/10 text-white transition hover:bg-white/20 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-brand"
              >
                <ChevronRight aria-hidden="true" className="h-4 w-4" />
              </button>
            )}
            {appNavItems.length > 0 && (
              <div className="hidden shrink-0 xl:block">{appNav}</div>
            )}
          </div>
        </nav>
      </div>

      {/* -------- mobile drawer -------- */}
      {menuOpen && (
        <div className="border-t border-white/10 bg-brand-dim lg:hidden">
          <div className="mx-auto max-w-page space-y-4 px-4 py-4">
            {appNavItems.length > 0 && (
              <div className="flex flex-wrap gap-1">{appNav}</div>
            )}
            <form onSubmit={submitSearch} className="relative block">
              <Search className="pointer-events-none absolute left-4 top-1/2 h-4 w-4 -translate-y-1/2 text-white/60" />
              <input
                type="text"
                aria-label="Tìm kiếm sự kiện"
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Bạn tìm gì hôm nay?"
                className="w-full rounded-full border border-white/15 bg-white/10 py-2.5 pl-4 pr-4 text-sm text-white placeholder-white/50 outline-none focus:border-brand"
              />
            </form>
            <ul className="grid grid-cols-2 gap-1">
              {categories.map((category) => {
                const href = categoryHref(category.slug)
                return (
                  <li key={category.slug}>
                    <a
                      href={href}
                      onClick={(e) => {
                        setMenuOpen(false)
                        followNavItem(e, href)
                      }}
                      className="flex items-center gap-1 rounded-lg px-3 py-2.5 text-sm font-medium text-white/85 transition hover:bg-white/10"
                    >
                      {category.name}
                    </a>
                  </li>
                )
              })}
            </ul>
            <div className="flex flex-wrap items-center gap-2 pt-1">
              <a
                href="/create"
                onClick={(e) => {
                  e.preventDefault()
                  navigate('/create')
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
                    navigate('/auth')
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
                    handleLogout()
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
