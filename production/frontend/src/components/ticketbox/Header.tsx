import { useAuth } from '../../shared/auth';
import { SearchBar } from './SearchBar';

export interface HeaderNavItem {
  label: string;
  route: string;
  icon?: string;
}

interface HeaderProps {
  navItems: HeaderNavItem[];
  activeRoute: string;
  onNavigate: (route: string) => void;
  onSearch?: (value: string) => void;
  searchValue?: string;
  onSearchChange?: (value: string) => void;
  onCreateEvent?: () => void;
}

/**
 * Single site-wide header (rendered once, at the root layout level).
 * Left: logo · Center: event search · Right: create-event CTA + auth/avatar.
 */
export function Header({
  navItems,
  activeRoute,
  onNavigate,
  onSearch,
  searchValue,
  onSearchChange,
  onCreateEvent,
}: HeaderProps) {
  const { isAuthenticated, isLoading, session, login, logout } = useAuth();
  const userName = session?.userName ?? session?.subject;
  const avatarLetter = userName?.[0]?.toUpperCase() ?? 'U';

  return (
    <header className="tb-header">
      <div className="tb-header-inner">
        <button
          type="button"
          className="tb-logo"
          onClick={() => onNavigate('home')}
          aria-label="Về trang chủ"
        >
          <span className="tb-logo-mark" aria-hidden="true">
            🎟️
          </span>
          <span className="tb-logo-name">
            Ticket<em>Hub</em>
          </span>
        </button>

        <nav className="tb-nav" aria-label="Điều hướng chính">
          {navItems.map((item) => (
            <button
              key={item.route}
              type="button"
              className={`tb-nav-item${activeRoute === item.route ? ' tb-active' : ''}`}
              onClick={() => onNavigate(item.route)}
            >
              {item.icon ? `${item.icon} ` : ''}
              {item.label}
            </button>
          ))}
        </nav>

        <div className="tb-header-search">
          <SearchBar
            value={searchValue}
            onChange={onSearchChange}
            onSearch={onSearch}
          />
        </div>

        <div className="tb-header-actions">
          {onCreateEvent && (
            <button type="button" className="tb-btn tb-btn-primary" onClick={onCreateEvent}>
              ➕ Tạo sự kiện
            </button>
          )}

          {isLoading ? (
            <span style={{ color: 'var(--tb-muted)', fontSize: '0.85rem' }}>Đang kiểm tra...</span>
          ) : isAuthenticated ? (
            <div className="tb-user" title={userName ?? 'Tài khoản'}>
              <span className="tb-avatar">{avatarLetter}</span>
              <span className="tb-user-name">{userName ?? 'Tài khoản'}</span>
              <button
                type="button"
                className="tb-btn tb-btn-ghost"
                style={{ padding: '5px 12px', fontSize: '0.8rem' }}
                onClick={() => void logout()}
              >
                Đăng xuất
              </button>
            </div>
          ) : (
            <>
              <button type="button" className="tb-btn tb-btn-ghost" onClick={login}>
                Đăng nhập
              </button>
              <button type="button" className="tb-btn tb-btn-primary" onClick={login}>
                Đăng ký
              </button>
            </>
          )}
        </div>
      </div>

      <div className="tb-header-mobile-search">
        <SearchBar value={searchValue} onChange={onSearchChange} onSearch={onSearch} />
      </div>
    </header>
  );
}
