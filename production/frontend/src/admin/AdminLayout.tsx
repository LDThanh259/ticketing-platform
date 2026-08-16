import { useState } from 'react';
import { useAuth } from '../shared/auth';
import { PermissionGuard } from '../shared/PermissionGuard';
import { UsersPage } from './users/UsersPage';
import { RolesPage } from './roles/RolesPage';
import { PermissionsPage } from './permissions/PermissionsPage';
import { OrgMembersPage } from './orgs/OrgMembersPage';
import { AuditLogsPage } from './audit/AuditLogsPage';
import './admin.css';

type AdminTab = 'users' | 'roles' | 'permissions' | 'orgs' | 'audit';

export function AdminLayout() {
  const { session, logout, rateLimited } = useAuth();
  const [activeTab, setActiveTab] = useState<AdminTab>('users');

  return (
    <div className="admin-layout">
      <aside className="admin-sidebar">
        <div className="admin-brand">
          <div className="admin-brand-icon">🎟️</div>
          <span>Identity Admin</span>
        </div>

        <nav className="nav-group">
          <PermissionGuard permissionKey="identity.users.read.global">
            <button
              className={`nav-item ${activeTab === 'users' ? 'active' : ''}`}
              onClick={() => setActiveTab('users')}
            >
              👥 Users
            </button>
          </PermissionGuard>

          <PermissionGuard permissionKey="identity.roles.manage.global">
            <button
              className={`nav-item ${activeTab === 'roles' ? 'active' : ''}`}
              onClick={() => setActiveTab('roles')}
            >
              🛡️ Roles
            </button>
          </PermissionGuard>

          <PermissionGuard permissionKey="identity.permissions.manage.global">
            <button
              className={`nav-item ${activeTab === 'permissions' ? 'active' : ''}`}
              onClick={() => setActiveTab('permissions')}
            >
              🔑 Permissions
            </button>
          </PermissionGuard>

          <PermissionGuard permissionKey="identity.roles.manage.org">
            <button
              className={`nav-item ${activeTab === 'orgs' ? 'active' : ''}`}
              onClick={() => setActiveTab('orgs')}
            >
              🏢 Org Members
            </button>
          </PermissionGuard>

          <PermissionGuard permissionKey="identity.audit.read.global">
            <button
              className={`nav-item ${activeTab === 'audit' ? 'active' : ''}`}
              onClick={() => setActiveTab('audit')}
            >
              📋 Audit Logs
            </button>
          </PermissionGuard>
        </nav>
      </aside>

      <main className="admin-main">
        <header className="admin-header">
          <div style={{ fontSize: '0.9rem', color: 'var(--text-muted)' }}>
            Environment: <strong>{import.meta.env.MODE}</strong>
          </div>

          <div className="user-badge">
            <div className="user-avatar">
              {session?.userName?.[0]?.toUpperCase() ?? session?.subject?.[0]?.toUpperCase() ?? 'A'}
            </div>
            <div style={{ display: 'flex', flexDirection: 'column' }}>
              <span style={{ fontWeight: 600, fontSize: '0.9rem' }}>
                {session?.userName ?? session?.subject ?? 'Guest User'}
              </span>
              <span style={{ fontSize: '0.75rem', color: 'var(--text-muted)' }}>
                Strength: {session?.authStrength ?? 'guest'}
              </span>
            </div>

            <button
              className="btn btn-secondary"
              style={{ marginLeft: '1rem', padding: '0.4rem 0.8rem' }}
              onClick={logout}
            >
              Logout
            </button>
          </div>
        </header>

        {rateLimited.isRateLimited && (
          <div style={{ background: 'rgba(245, 158, 11, 0.2)', borderBottom: '1px solid rgba(245, 158, 11, 0.4)', padding: '0.75rem 2rem', color: '#fbbf24', fontSize: '0.9rem' }}>
            ⚠️ Too many requests. Rate limit active. Please try again in {rateLimited.retryAfterSeconds ?? 60}s.
          </div>
        )}

        <div className="admin-content">
          {activeTab === 'users' && <UsersPage />}
          {activeTab === 'roles' && <RolesPage />}
          {activeTab === 'permissions' && <PermissionsPage />}
          {activeTab === 'orgs' && <OrgMembersPage />}
          {activeTab === 'audit' && <AuditLogsPage />}
        </div>
      </main>
    </div>
  );
}
