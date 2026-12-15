import {
  ArrowUpDown,
  Ban,
  Bell,
  Building2,
  CalendarDays,
  Check,
  ChevronDown,
  CircleCheck,
  CircleSlash,
  Download,
  Eye,
  FileText,
  Globe,
  Image,
  Info,
  KeyRound,
  LayoutDashboard,
  Lock,
  LogOut,
  MapPin,
  Palette,
  Plus,
  RefreshCw,
  ScrollText,
  Search,
  Settings,
  Shield,
  ShieldCheck,
  SlidersHorizontal,
  Smartphone,
  SquarePen,
  Store,
  Table2,
  Ticket,
  Trash2,
  TrendingUp,
  User,
  UserCog,
  Users,
  Wallet,
  X,
  type LucideIcon,
} from 'lucide-react';

/**
 * Khóa tên icon cho route + bộ icon dùng chung trong admin.
 * Thay emoji bằng SVG stroke 1.5 (đúng ngôn ngữ của prototype hướng C):
 * icon chỉ dùng khi nó mang thông tin, không dùng để trang trí.
 * `LucideIcon` mặc định đã là stroke-width 1.5, khung 24x24.
 */
export const ROUTE_ICONS = {
  grid: LayoutDashboard,
  imports: Download,
  table: Table2,
  wallet: Wallet,
  file: FileText,
  shield: Shield,
  users: Users,
  key: KeyRound,
  building: Building2,
  userCog: UserCog,
  audit: ScrollText,
  bell: Bell,
  ticket: Ticket,
  settings: Settings,
  device: Smartphone,
  store: Store,
  user: User,
  globe: Globe,
  palette: Palette,
} satisfies Record<string, LucideIcon>;

export type RouteIconKey = keyof typeof ROUTE_ICONS;

export const UI_ICONS = {
  ban: Ban,
  bell: Bell,
  calendar: CalendarDays,
  check: Check,
  chevronDown: ChevronDown,
  circleCheck: CircleCheck,
  circleSlash: CircleSlash,
  close: X,
  download: Download,
  edit: SquarePen,
  eye: Eye,
  image: Image,
  info: Info,
  lock: Lock,
  logout: LogOut,
  mapPin: MapPin,
  plus: Plus,
  refresh: RefreshCw,
  search: Search,
  shieldCheck: ShieldCheck,
  sliders: SlidersHorizontal,
  sort: ArrowUpDown,
  trash: Trash2,
  trend: TrendingUp,
  wallet: Wallet,
} satisfies Record<string, LucideIcon>;

export type UiIconKey = keyof typeof UI_ICONS;

/** Icon fallback cho route không có trong bảng (không nên xảy ra). */
export function routeIcon(key: string): LucideIcon {
  return ROUTE_ICONS[key as RouteIconKey] ?? FileText;
}
