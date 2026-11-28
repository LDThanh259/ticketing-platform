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
import DashboardDefault from './views/admin/default';
import Profile from './views/admin/profile';
import { EventReviewPage } from './admin/catalog/EventReviewPage';
import { FeePoliciesPage } from './admin/finance/FeePoliciesPage';
import { PaymentReviewPage } from './admin/finance/PaymentReviewPage';
import { OrdersPage } from './operations/OrdersPage';
import { PayoutsPage } from './admin/finance/PayoutsPage';
import { OutboxPage } from './admin/operations/OutboxPage';

// Identity pages follow BE permission policies; admin tools default to the admin role.
// The notification inbox is session-scoped, matching its backend's [Authorize] policy.

/** Các nhóm hiển thị trên rail; thứ tự trực quan được giữ theo mẫu admin. */
export const ADMIN_NAV_GROUPS = [
  'Tổng quan',
  'Tài chính',
  'Danh tính',
  'Thông báo',
  'Hệ thống',
] as const;

export type AdminNavGroup = (typeof ADMIN_NAV_GROUPS)[number];

// `icon` là KHÓA TÊN ICON (không phải ký tự) — xem components/sidebar/routeIcons.tsx.
// Trước đây ở đây là emoji (🗂️ 🏠 👥 …); thiết kế mới cấm emoji làm icon.
// `group` chỉ dùng để chia rail thành các khối, không ảnh hưởng quyền.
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
    group: 'Tổng quan',
    component: DashboardDefault,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Duyệt sự kiện',
    path: 'event-review',
    icon: 'table',
    group: 'Tổng quan',
    component: EventReviewPage,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Rà soát thanh toán',
    path: 'payment-review',
    icon: 'wallet',
    group: 'Tài chính',
    component: PaymentReviewPage,
    permissionKey: 'financial.payments.review.global',
  },
  {
    name: 'Chính sách phí',
    path: 'fee-policies',
    icon: 'settings',
    group: 'Tài chính',
    component: FeePoliciesPage,
    permissionKey: 'financial.fee-policies.manage.global',
  },
  {
    name: 'Đơn hàng và vé',
    path: 'orders',
    icon: 'table',
    group: 'Tài chính',
    component: OrdersPage,
    permissionKey: 'financial.payments.review.global',
  },
  {
    name: 'Chi trả ban tổ chức',
    path: 'payouts',
    icon: 'wallet',
    group: 'Tài chính',
    component: PayoutsPage,
    permissionKey: 'financial.payouts.manage.global',
  },
  {
    name: 'Hàng chờ sự kiện',
    path: 'outbox',
    icon: 'audit',
    group: 'Hệ thống',
    component: OutboxPage,
    roleName: 'admin',
  },
  {
    name: 'Người dùng',
    path: 'users',
    icon: 'users',
    group: 'Danh tính',
    component: UsersPage,
    permissionKey: 'identity.users.read.global',
  },
  {
    name: 'Vai trò',
    path: 'roles',
    icon: 'shield',
    group: 'Danh tính',
    component: RolesPage,
    permissionKey: 'identity.roles.manage.global',
  },
  {
    name: 'Quyền',
    path: 'permissions',
    icon: 'key',
    group: 'Danh tính',
    component: PermissionsPage,
    permissionKey: 'identity.permissions.manage.global',
  },
  {
    name: 'Tổ chức',
    path: 'organizations',
    icon: 'building',
    group: 'Danh tính',
    component: OrganizationManagementPage,
    permissionKey: 'identity.organizations.read.global',
  },
  {
    name: 'Thành viên tổ chức',
    path: 'orgs',
    icon: 'userCog',
    group: 'Danh tính',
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
    name: 'Cấu hình nội dung',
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
    name: 'Tùy chọn nhận tin',
    path: 'notification-preferences',
    icon: 'settings',
    group: 'Thông báo',
    component: PreferencesPage,
  },
  {
    name: 'Thiết bị nhận tin',
    path: 'device-tokens',
    icon: 'device',
    group: 'Thông báo',
    component: DeviceTokensPage,
  },
  {
    name: 'Hồ sơ quản trị',
    path: 'profile',
    icon: 'user',
    group: 'Hệ thống',
    component: Profile,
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
