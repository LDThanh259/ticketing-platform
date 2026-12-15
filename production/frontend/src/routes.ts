import { lazy } from 'react';
import type { AppRoute } from './components/types';
const UsersPage = lazy(() => import('./admin/users/UsersPage').then((module) => ({ default: module.UsersPage })));
const RolesPage = lazy(() => import('./admin/roles/RolesPage').then((module) => ({ default: module.RolesPage })));
const PermissionsPage = lazy(() => import('./admin/permissions/PermissionsPage').then((module) => ({ default: module.PermissionsPage })));
const OrgMembersPage = lazy(() => import('./admin/orgs/OrgMembersPage').then((module) => ({ default: module.OrgMembersPage })));
const OrganizationManagementPage = lazy(() => import('./admin/orgs/OrganizationManagementPage').then((module) => ({ default: module.OrganizationManagementPage })));
const AuditLogsPage = lazy(() => import('./admin/audit/AuditLogsPage').then((module) => ({ default: module.AuditLogsPage })));
const NotificationsPage = lazy(() => import('./admin/notification/NotificationsPage').then((module) => ({ default: module.NotificationsPage })));
const NotificationConfigPage = lazy(() => import('./admin/notification/NotificationConfigPage').then((module) => ({ default: module.NotificationConfigPage })));
const PreferencesPage = lazy(() => import('./admin/notification/PreferencesPage').then((module) => ({ default: module.PreferencesPage })));
const DeviceTokensPage = lazy(() => import('./admin/notification/DeviceTokensPage').then((module) => ({ default: module.DeviceTokensPage })));
const DashboardDefault = lazy(() => import('./views/admin/default'));
const Profile = lazy(() => import('./views/admin/profile'));
const EventReviewPage = lazy(() => import('./admin/catalog/EventReviewPage').then((module) => ({ default: module.EventReviewRoute })));
const TicketboxImportsPage = lazy(() => import('./admin/catalog/TicketboxImportsPage'));
const FeePoliciesPage = lazy(() => import('./admin/finance/FeePoliciesPage').then((module) => ({ default: module.FeePoliciesPage })));
const PaymentReviewPage = lazy(() => import('./admin/finance/PaymentReviewPage').then((module) => ({ default: module.PaymentReviewPage })));
const OrdersPage = lazy(() => import('./operations/OrdersPage').then((module) => ({ default: module.OrdersPage })));
const PayoutsPage = lazy(() => import('./admin/finance/PayoutsPage').then((module) => ({ default: module.PayoutsPage })));
const OutboxPage = lazy(() => import('./admin/operations/OutboxPage').then((module) => ({ default: module.OutboxPage })));

// Identity pages follow BE permission policies; admin tools default to the admin role.
// The notification inbox is session-scoped, matching its backend's [Authorize] policy.

/** Nhóm hiển thị trên rail. Thứ tự nhóm là thứ tự xuất hiện lần đầu. */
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
// `group` chỉ dùng để chia rail thành các khối, không ảnh hưởng quyền hay thứ tự.
// THỨ TỰ MẢNG GIỮ NGUYÊN: AdminIndex (/admin) điều hướng tới route đầu tiên
// mà phiên đó được phép — đổi thứ tự sẽ đổi hành vi đó.
export const adminRoutes: (AppRoute & {
  roleName?: string;
  group?: AdminNavGroup;
  authenticatedOnly?: boolean;
  requirePrivilegedMfa?: boolean;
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
    name: 'Nhập từ Ticketbox',
    path: 'imports',
    icon: 'imports',
    group: 'Tổng quan',
    component: TicketboxImportsPage,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Rà soát thanh toán',
    path: 'payment-review',
    icon: 'wallet',
    group: 'Tài chính',
    component: PaymentReviewPage,
    requirePrivilegedMfa: true,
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
    name: 'Đơn hàng & vé',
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
    requirePrivilegedMfa: true,
  },
  {
    name: 'Người dùng',
    path: 'users',
    icon: 'users',
    group: 'Danh tính',
    component: UsersPage,
    requirePrivilegedMfa: true,
    permissionKey: 'identity.users.read.global',
  },
  {
    name: 'Vai trò',
    path: 'roles',
    icon: 'shield',
    group: 'Danh tính',
    component: RolesPage,
    requirePrivilegedMfa: true,
    permissionKey: 'identity.roles.manage.global',
  },
  {
    name: 'Quyền',
    path: 'permissions',
    icon: 'key',
    group: 'Danh tính',
    component: PermissionsPage,
    requirePrivilegedMfa: true,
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
    requirePrivilegedMfa: true,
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
    requirePrivilegedMfa: true,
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
    name: 'Hồ sơ',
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
  requirePrivilegedMfa?: boolean;
})[];
