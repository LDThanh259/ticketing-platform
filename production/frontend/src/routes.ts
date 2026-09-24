import type { AppRoute } from './components/types';
import { UsersPage } from './admin/users/UsersPage';
import { RolesPage } from './admin/roles/RolesPage';
import { PermissionsPage } from './admin/permissions/PermissionsPage';
import { OrgMembersPage } from './admin/orgs/OrgMembersPage';
import { OrganizationManagementPage } from './admin/orgs/OrganizationManagementPage';
import { AuditLogsPage } from './admin/audit/AuditLogsPage';
import { NotificationsPage } from './admin/notification/NotificationsPage';
import { TemplatesPage } from './admin/notification/TemplatesPage';
import { PreferencesPage } from './admin/notification/PreferencesPage';
import { DeviceTokensPage } from './admin/notification/DeviceTokensPage';
import ThemeLab from './theme/ThemeLab';
import DashboardDefault from './views/admin/default';
import DataTables from './views/admin/dataTables';
import NFTMarketplace from './views/admin/marketplace';
import Profile from './views/admin/profile';
import RTL from './views/admin/rtl';
import { EventReviewPage } from './admin/catalog/EventReviewPage';

// Identity pages follow BE permission policies; remaining admin tools require the admin role.
export const adminRoutes: (AppRoute & { roleName?: string })[] = [
  {
    name: 'Duyệt sự kiện',
    path: 'event-review',
    icon: '🗂️',
    component: EventReviewPage,
    permissionKey: 'catalog.events.read.admin',
  },
  {
    name: 'Main Dashboard',
    path: 'dashboard',
    icon: '🏠',
    component: DashboardDefault,
  },
  {
    name: 'Users',
    path: 'users',
    icon: '👥',
    component: UsersPage,
    permissionKey: 'identity.users.read.global',
  },
  {
    name: 'Roles',
    path: 'roles',
    icon: '🛡️',
    component: RolesPage,
    permissionKey: 'identity.roles.manage.global',
  },
  {
    name: 'Permissions',
    path: 'permissions',
    icon: '🔑',
    component: PermissionsPage,
    permissionKey: 'identity.permissions.manage.global',
  },
  {
    name: 'Organizations',
    path: 'organizations',
    icon: '🏢',
    component: OrganizationManagementPage,
    permissionKey: 'identity.organizations.read.global',
  },
  {
    name: 'Org Members',
    path: 'orgs',
    icon: '🏢',
    component: OrgMembersPage,
    permissionKey: 'identity.roles.manage.org',
  },
  {
    name: 'Audit Logs',
    path: 'audit',
    icon: '📋',
    component: AuditLogsPage,
    permissionKey: 'identity.audit.read.global',
    secondary: true,
  },
  {
    name: 'Notifications',
    path: 'notifications',
    icon: '🔔',
    component: NotificationsPage,
  },
  {
    name: 'Notification Templates',
    path: 'notification-templates',
    icon: '🎫',
    component: TemplatesPage,
  },
  {
    name: 'Notification Preferences',
    path: 'notification-preferences',
    icon: '⚙️',
    component: PreferencesPage,
  },
  {
    name: 'Device Tokens',
    path: 'device-tokens',
    icon: '📲',
    component: DeviceTokensPage,
  },
  {
    name: 'Data Tables',
    path: 'data-tables',
    icon: '📊',
    component: DataTables,
  },
  {
    name: 'NFT Marketplace',
    path: 'marketplace',
    icon: '🛒',
    component: NFTMarketplace,
    secondary: true,
  },
  {
    name: 'Profile',
    path: 'profile',
    icon: '👤',
    component: Profile,
  },
  {
    name: 'RTL Admin',
    path: 'rtl',
    icon: '🌐',
    component: RTL,
  },
  {
    name: 'Theme Lab',
    path: 'theme-lab',
    icon: '🎨',
    component: ThemeLab,
    secondary: true,
  },
].map((route) => route.permissionKey ? route : { ...route, roleName: 'admin' });
