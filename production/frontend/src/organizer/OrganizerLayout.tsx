import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import {
  ChevronDown,
  FileText,
  Folder,
  LogOut,
  PieChart,
  Plus,
  User,
} from 'lucide-react';
import { useAuth } from '../shared/auth';
import { apiFetch } from '../shared/apiClient.v2';
import { getCurrentOrganizationId, setCurrentOrganizationId } from '../shared/organizationContext';

export type OrganizerNavItem = 'events' | 'reports' | 'terms';

export interface OrganizerLayoutProps {
  /** Mục đang active trong sidebar */
  activeItem: OrganizerNavItem;
  /** Nội dung bên trái header (tiêu đề trang / tên sự kiện) */
  title: ReactNode;
  /** Khu vực giữa header (vd: step tabs của wizard) */
  headerCenter?: ReactNode;
  /** Khu vực hành động bên phải header. Mặc định: nút "Tạo sự kiện" */
  headerActions?: ReactNode;
  onCreateEvent?: () => void;
  /** Điều hướng sidebar: click "Sự kiện của tôi" → danh sách sự kiện */
  onNavigate?: (item: OrganizerNavItem) => void;
  onNavigateAccount?: () => void;
  onLogout?: () => void;
  children: ReactNode;
}

// ============================================================
// Left Sidebar — Organizer Center
// ============================================================

function OrganizerSidebar({
  activeItem,
  onNavigate,
  userName,
}: {
  activeItem: OrganizerNavItem;
  onNavigate?: (item: OrganizerNavItem) => void;
  userName?: string;
}) {
  const [organizations, setOrganizations] = useState<{ id: string; displayName: string }[]>([]);
  const [organizationId, setOrganizationId] = useState(getCurrentOrganizationId() ?? '');
  useEffect(() => {
    let active = true;
    void apiFetch<{ id: string; displayName: string }[]>('/api/v1/identity/my-organizations')
      .then((items) => {
        if (!active) return;
        setOrganizations(items);
        const current = getCurrentOrganizationId();
        const selected = items.find((item) => item.id === current)?.id ?? items[0]?.id;
        if (selected && selected !== current) {
          setOrganizationId(selected);
          setCurrentOrganizationId(selected);
        }
      })
      .catch(() => {
        // The optional organization selector can remain hidden on network failure.
      });
    return () => { active = false; };
  }, []);
  const items: { key: OrganizerNavItem; label: string; icon: typeof PieChart }[] = [
    { key: 'events', label: 'Sự kiện của tôi', icon: PieChart },
    { key: 'reports', label: 'Quản lý báo cáo', icon: Folder },
    { key: 'terms', label: 'Điều khoản cho Ban tổ chức', icon: FileText },
  ];

  return (
    <aside className="hidden w-60 shrink-0 flex-col border-r border-[#1f2937] bg-[#111419] lg:flex">
      {/* Header: logo + dropdown */}
      <div className="flex items-center justify-between border-b border-[#1f2937] px-5 py-5">
        <div className="flex items-center gap-2.5">
          <div className="grid h-8 w-8 place-items-center rounded-lg bg-[#22c55e] text-sm font-black text-black">
            tb
          </div>
          <span className="text-sm font-black uppercase tracking-wide text-white">
            Organizer Center
          </span>
        </div>
        {organizations.length > 0 ? (
          <select aria-label="Organization" value={organizationId} onChange={(event) => {
            setOrganizationId(event.target.value);
            setCurrentOrganizationId(event.target.value);
          }} className="max-w-28 rounded bg-[#1c212b] px-1 py-1 text-[10px] text-white">
            {organizations.map((organization) => <option key={organization.id} value={organization.id}>{organization.displayName}</option>)}
          </select>
        ) : <ChevronDown className="h-4 w-4 text-[#6b7280]" />}
      </div>

      {/* Menu */}
      <nav className="flex-1 space-y-1 px-3 py-4">
        {items.map((item) => (
          <button
            key={item.key}
            type="button"
            onClick={() => onNavigate?.(item.key)}
            className={`flex w-full items-center gap-3 rounded-lg px-3 py-2.5 text-[13px] font-semibold transition ${activeItem === item.key
                ? 'bg-[#22c55e]/10 text-[#22c55e]'
                : 'text-[#9ca3af] hover:bg-[#1f2937] hover:text-white'
              }`}
          >
            <item.icon className="h-4 w-4 shrink-0" />
            {item.label}
          </button>
        ))}
      </nav>

      {/* Footer: language selector */}
      <div className="border-t border-[#1f2937] px-5 py-4">
        <div className="flex items-center justify-between text-xs text-[#9ca3af]">
          <span>Ngôn ngữ</span>
          <button
            type="button"
            className="flex items-center gap-1.5 rounded-md bg-[#1f2937] px-2.5 py-1.5 text-xs font-semibold text-white transition hover:bg-[#2d323f]"
          >
            <span>Vie 🇻🇳</span>
            <ChevronDown className="h-3 w-3 text-[#6b7280]" />
          </button>
        </div>
        {userName && (
          <div className="mt-3 flex items-center gap-2 border-t border-[#1f2937] pt-3">
            <div className="grid h-7 w-7 place-items-center rounded-full bg-[#22c55e] text-[10px] font-black text-black">
              {userName.slice(0, 1).toUpperCase()}
            </div>
            <span className="truncate text-xs font-medium text-[#d1d5db]">{userName}</span>
          </div>
        )}
      </div>
    </aside>
  );
}

// ============================================================
// Account dropdown (avatar) — lấy đúng thông tin từ session
// ============================================================

function AccountMenu({
  userName,
  onNavigateAccount,
  onLogout,
}: {
  userName?: string;
  onNavigateAccount?: () => void;
  onLogout?: () => void;
}) {
  const [open, setOpen] = useState(false);
  const label = userName?.trim() || 'Tài khoản';
  const initial = label.slice(0, 1).toUpperCase();

  return (
    <div className="relative">
      <button
        type="button"
        aria-label="Tài khoản"
        onClick={() => setOpen((v) => !v)}
        className="flex h-9 items-center gap-2 rounded-full border border-[#1f2937] bg-[#1c212b] py-1 pl-1 pr-2.5 transition hover:border-[#22c55e]"
      >
        <span className="grid h-7 w-7 place-items-center rounded-full bg-gradient-to-br from-amber-400 to-orange-500 text-[11px] font-black text-white">
          {initial}
        </span>
        <span className="hidden max-w-28 truncate text-xs font-semibold text-white sm:block">
          {label}
        </span>
      </button>

      {open && (
        <div className="absolute right-0 top-12 z-50 w-56 overflow-hidden rounded-lg bg-[#1c212b] py-2 shadow-2xl ring-1 ring-[#2d323f]">
          <div className="border-b border-[#2d323f] px-4 py-2.5">
            <p className="truncate text-xs font-bold text-white">{label}</p>
            <p className="mt-0.5 text-[10px] text-[#6b7280]">Đã đăng nhập</p>
          </div>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              onNavigateAccount?.();
            }}
            className="flex w-full items-center gap-3 px-4 py-2.5 text-left text-sm text-[#d1d5db] transition hover:bg-[#2d323f] hover:text-white"
          >
            <User className="h-4 w-4 text-[#6b7280]" />
            Tài khoản của tôi
          </button>
          <button
            type="button"
            onClick={() => {
              setOpen(false);
              onLogout?.();
            }}
            className="flex w-full items-center gap-3 px-4 py-2.5 text-left text-sm text-[#d1d5db] transition hover:bg-[#2d323f] hover:text-white"
          >
            <LogOut className="h-4 w-4 text-[#6b7280]" />
            Đăng xuất
          </button>
        </div>
      )}
    </div>
  );
}

// ============================================================
// OrganizerLayout — shell dùng chung (sidebar + header)
// ============================================================

export default function OrganizerLayout({
  activeItem,
  title,
  headerCenter,
  headerActions,
  onCreateEvent,
  onNavigate,
  onNavigateAccount,
  onLogout,
  children,
}: OrganizerLayoutProps) {
  const { session } = useAuth();
  const userName = session?.userName ?? session?.subject;

  return (
    <div className="flex h-screen overflow-hidden bg-[#111419] text-white">
      {/* ── LEFT SIDEBAR ── */}
      <OrganizerSidebar activeItem={activeItem} onNavigate={onNavigate} userName={userName} />

      {/* ── MAIN COLUMN ── */}
      <div className="flex min-w-0 flex-1 flex-col overflow-hidden">
        {/* Top bar */}
        <header className="flex h-16 shrink-0 items-center justify-between gap-3 border-b border-[#1f2937] bg-[#111419] px-5 sm:px-7">
          <div className="min-w-0 flex-1">{title}</div>

          {headerCenter && (
            <div className="hidden flex-1 justify-center md:flex">{headerCenter}</div>
          )}

          <div className="flex min-w-0 max-w-[70vw] shrink items-center justify-end gap-2.5 overflow-x-auto">
            {headerActions ?? (
              <button
                type="button"
                onClick={onCreateEvent}
                className="inline-flex items-center gap-1.5 rounded-lg bg-[#22c55e] px-4 py-2 text-xs font-bold text-black transition hover:brightness-110"
              >
                <Plus className="h-4 w-4" strokeWidth={3} />
                Tạo sự kiện
              </button>
            )}
            <AccountMenu
              userName={userName}
              onNavigateAccount={onNavigateAccount}
              onLogout={onLogout}
            />
          </div>
        </header>

        {/* Scrollable content */}
        <main className="flex-1 overflow-y-auto">{children}</main>
      </div>
    </div>
  );
}
