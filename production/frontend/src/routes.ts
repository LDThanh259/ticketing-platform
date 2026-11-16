import type { AppRoute } from './components/types';
import { UsersPage } from './admin/users/UsersPage';
import { RolesPage } from './admin/roles/RolesPage';
import { PermissionsPage } from './admin/permissions/PermissionsPage';
import { OrgMembersPage } from './admin/orgs/OrgMembersPage';
import { OrganizationManagementPage } from './admin/orgs/OrganizationManagementPage';
import { AuditLogsPage } from './admin/audit/AuditLogsPage';
import { NotificationsPage } from './admin/notification/NotificationsPage';
import { NotificationConfigPage } from './admin/notification/NotificationConfigPage';
import { PreferencesPage } from './admin/notification/PreferencesPage';
import { DeviceTokensPage } from './admin/notification/DeviceTokensPage';
import ThemeLab from './theme/ThemeLab';
import DashboardDefault from './views/admin/default';
import DataTables from './views/admin/dataTables';
import NFTMarketplace from './views/admin/marketplace';
import Profile from './views/admin/profile';
import RTL from './views/admin/rtl';
import { EventReviewPage } from './admin/catalog/EventReviewPage';
import { FeePoliciesPage } from './admin/finance/FeePoliciesPage';
import { PaymentReviewPage } from './admin/finance/PaymentReviewPage';
import { OrdersPage } from './operations/OrdersPage';
import { PayoutsPage } from './admin/finance/PayoutsPage';
import { OutboxPage } from './admin/operations/OutboxPage';
import { MediaAssetsPage } from './admin/operations/MediaAssetsPage';

// Identity pages follow BE permission policies; admin tools default to the admin role.
// The notification inbox is session-scoped, matching its backend's [Authorize] policy.

/** Nhóm hiển thị trên rail. Thứ tự nhóm là thứ tự xuất hiện lần đầu. */
export const ADMIN_NAV_GROUPS = ['Vận hành', 'Hệ thống', 'Thông báo', 'Khác'] as const;

export type AdminNavGroup = (typeof ADMIN_NAV_GROUPS)[number];

// `icon` là KHÓA TÊN ICON (không phải ký tự) — xem components/sidebar/routeIcons.tsx.
// Trước đây ở đây là emoji (🗂️ 🏠 👥 …); thiết kế mới cấm emoji làm icon.
// `group` chỉ dùng để chia rail thành các khối, không ảnh hưởng quyền hay thứ tự.
// THỨ TỰ MẢNG GIỮ NGUYÊN: AdminIndex (/admin) điều hướng tới route đầu tiên
// mà phiên đó được phép — đổi thứ tự sẽ đổi hành vi đó.
export const adminRoutes: (AppRoute & {
  roleName?: string;
  group?: AdminNavGroup;
  authenticatedOnly?: boolean;
})[] = [
  {
    name: 'Tổng quan',
    path: 'dashboard',
    icon: 'grid',
    group: 'Vận hành',
    component: DashboardDefault,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Duyệt sự kiện',
    path: 'event-review',
    icon: 'table',
    group: 'Vận hành',
    component: EventReviewPage,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Rà soát thanh toán',
    path: 'payment-review',
    icon: 'wallet',
    group: 'Vận hành',
    component: PaymentReviewPage,
    permissionKey: 'financial.payments.review.global',
  },
  {
    name: 'Chính sách phí',
    path: 'fee-policies',
    icon: 'settings',
    group: 'Hệ thống',
    component: FeePoliciesPage,
    permissionKey: 'financial.fee-policies.manage.global',
  },
  {
    name: 'Đơn hàng & phát hành vé', path: 'orders', icon: 'table', group: 'Vận hành',
    component: OrdersPage, permissionKey: 'financial.payments.review.global',
  },
  {
    name: 'Chi trả ban tổ chức', path: 'payouts', icon: 'wallet', group: 'Vận hành',
    component: PayoutsPage, permissionKey: 'financial.payouts.manage.global',
  },
  {
    name: 'Hàng chờ sự kiện', path: 'outbox', icon: 'audit', group: 'Hệ thống',
    component: OutboxPage, roleName: 'admin',
  },
  {
    name: 'Tài nguyên media', path: 'media-assets', icon: 'file', group: 'Hệ thống',
    component: MediaAssetsPage, permissionKeys: ['media.assets.read.org', 'media.assets.read.global'],
  },
  {
    name: 'Người dùng',
    path: 'users',
    icon: 'users',
    group: 'Vận hành',
    component: UsersPage,
    permissionKey: 'identity.users.read.global',
  },
  {
    name: 'Vai trò',
    path: 'roles',
    icon: 'shield',
    group: 'Hệ thống',
    component: RolesPage,
    permissionKey: 'identity.roles.manage.global',
  },
  {
    name: 'Quyền',
    path: 'permissions',
    icon: 'key',
    group: 'Hệ thống',
    component: PermissionsPage,
    permissionKey: 'identity.permissions.manage.global',
  },
  {
    name: 'Tổ chức',
    path: 'organizations',
    icon: 'building',
    group: 'Hệ thống',
    component: OrganizationManagementPage,
    permissionKey: 'identity.organizations.read.global',
  },
  {
    name: 'Thành viên tổ chức',
    path: 'orgs',
    icon: 'userCog',
    group: 'Hệ thống',
    component: OrgMembersPage,
    permissionKeys: [
      'identity.users.read.org',
      'identity.roles.manage.org',
      'identity.organizations.read.global',
      'identity.organizations.manage.global',
    ],
  },
  {
    name: 'Nhật ký kiểm toán',
    path: 'audit',
    icon: 'audit',
    group: 'Hệ thống',
    component: AuditLogsPage,
    permissionKey: 'identity.audit.read.global',
    secondary: true,
  },
  {
    name: 'Thông báo',
    path: 'notifications',
    icon: 'bell',
    group: 'Thông báo',
    component: NotificationsPage,
    authenticatedOnly: true,
  },
  {
    name: 'Cấu hình thông báo dùng chung',
    path: 'notification-config',
    icon: 'file',
    group: 'Thông báo',
    component: NotificationConfigPage,
    // Một màn cấu hình cho key hệ thống, mặc định sự kiện và override theo event.
    permissionKeys: [
      'notification.templates.system.manage',
      'notification.templates.event-defaults.manage',
      'notification.templates.event.manage',
    ],
  },
  {
    name: 'Tùy chọn thông báo',
    path: 'notification-preferences',
    icon: 'settings',
    group: 'Thông báo',
    component: PreferencesPage,
  },
  {
    name: 'Thiết bị nhận thông báo',
    path: 'device-tokens',
    icon: 'device',
    group: 'Thông báo',
    component: DeviceTokensPage,
  },
  {
    name: 'Bảng dữ liệu',
    path: 'data-tables',
    icon: 'table',
    group: 'Thông báo',
    component: DataTables,
  },
  {
    name: 'Chợ NFT',
    path: 'marketplace',
    icon: 'store',
    group: 'Khác',
    component: NFTMarketplace,
    secondary: true,
  },
  {
    name: 'Hồ sơ',
    path: 'profile',
    icon: 'user',
    group: 'Khác',
    component: Profile,
  },
  {
    name: 'Quản trị RTL',
    path: 'rtl',
    icon: 'globe',
    group: 'Khác',
    component: RTL,
  },
  {
    name: 'Thử giao diện',
    path: 'theme-lab',
    icon: 'palette',
    group: 'Khác',
    component: ThemeLab,
    secondary: true,
  },
].map((route) =>
  // Route nào không khai báo quyền nào thì mặc định role admin — như `permissionKeys`
  // (bất kỳ) cũng là một cách khai báo quyền, nên không bị gán roleName.
  route.permissionKey || route.permissionKeys || route.authenticatedOnly
    ? route
    : { ...route, roleName: 'admin' }
) as (AppRoute & {
  roleName?: string;
  group?: AdminNavGroup;
  authenticatedOnly?: boolean;
})[];
