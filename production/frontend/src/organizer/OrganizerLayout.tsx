import { useState } from 'react';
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
  /** Hiện cột phải (app download) — chỉ màn danh sách sự kiện cần */
  showRightRail?: boolean;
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
        <ChevronDown className="h-4 w-4 text-[#6b7280]" />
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
// Right Rail — App download
// ============================================================

// function RightRail() {
//   return (
//     <aside className="hidden w-72 shrink-0 flex-col gap-4 xl:flex">
//       <div className="rounded-xl bg-[#1c212b] p-4">
//         <p className="text-sm font-bold text-white">Tải ứng dụng Ticketbox Event Manager</p>
//         <div className="mt-4 flex items-center gap-4">
//           {/* QR code */}
//           <div className="grid h-20 w-20 shrink-0 place-items-center rounded-lg border border-[#2d323f] bg-white">
//             <svg viewBox="0 0 21 21" className="h-16 w-16 text-black">
//               <path
//                 fill="currentColor"
//                 d="M0 0h8v8H0zM3 3v2h2V3zM13 0h8v8h-8zM16 3v2h2V3zM0 13h8v8H0zM3 16v2h2v-2zM13 13h3v3h-3zM17 13h4v4h-4zM17 18h4v3h-4z"
//                 transform="scale(0.5)"
//               />
//             </svg>
//           </div>
//           {/* Store buttons */}
//           <div className="flex flex-col gap-2">
//             <button
//               type="button"
//               className="flex items-center gap-2 rounded-lg bg-[#2d323f] px-3 py-2 text-left transition hover:bg-[#383e4d]"
//             >
//               <svg viewBox="0 0 24 24" className="h-4 w-4 text-white" fill="currentColor">
//                 <path d="M3.6 1.8 13.7 12 3.6 22.2c-.4-.2-.6-.6-.6-1.1V2.9c0-.5.2-.9.6-1.1zM14.8 13.1l2.4 2.4-10 5.8 7.6-8.2zm6.1-2.2c.8.5 1.2 1.2 1.2 1.1 0 0 .3.6-.7 1.1l-2.9 1.7-2.7-2.8 2.6-2.9 2.5 1.8zM7.2 2.7l10 5.8-2.4 2.4-7.6-8.2z" />
//               </svg>
//               <span className="leading-tight">
//                 <span className="block text-[9px] uppercase text-[#9ca3af]">Coming soon</span>
//                 <span className="block text-[11px] font-bold text-white">Google Play</span>
//               </span>
//             </button>
//             <button
//               type="button"
//               className="flex items-center gap-2 rounded-lg bg-[#2d323f] px-3 py-2 text-left transition hover:bg-[#383e4d]"
//             >
//               <svg viewBox="0 0 24 24" className="h-4 w-4 text-white" fill="currentColor">
//                 <path d="M17.05 20.28c-.98.95-2.05.8-3.08.35-1.09-.46-2.09-.48-3.24 0-1.44.62-2.2.44-3.06-.35C2.79 15.25 3.51 7.59 9.05 7.31c1.35.07 2.29.74 3.08.8 1.18-.24 2.31-.93 3.57-.84 1.51.12 2.65.72 3.4 1.8-3.12 1.87-2.38 5.98.48 7.13-.57 1.5-1.31 2.99-2.54 4.09zM12.03 7.25c-.15-2.23 1.66-4.07 3.74-4.25.29 2.58-2.34 4.5-3.74 4.25z" />
//               </svg>
//               <span className="leading-tight">
//                 <span className="block text-[9px] uppercase text-[#9ca3af]">Coming soon</span>
//                 <span className="block text-[11px] font-bold text-white">App Store</span>
//               </span>
//             </button>
//           </div>
//         </div>
//       </div>
//     </aside>
//   );
// }

// ============================================================
// OrganizerLayout — shell dùng chung (sidebar + header + right rail)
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
  showRightRail = false,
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

          <div className="flex shrink-0 items-center gap-2.5">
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

      {/* ── RIGHT RAIL ── */}
      {/* {showRightRail && <RightRail />} */}
    </div>
  );
}
