import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';

export interface RoleDto {
  id: string;
  name: string;
  description?: string;
  scope: string;
  isSystem: boolean;
  permissionVersion: number;
  rowVersion: number;
}

export interface PermissionDto {
  id: string;
  key: string;
  module: string;
  scope: string;
  description?: string;
}

export function RolesPage() {
  const [roles, setRoles] = useState<RoleDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [selectedRole, setSelectedRole] = useState<RoleDto | null>(null);
  const [activeModal, setActiveModal] = useState<'create' | 'edit' | 'permissions' | null>(null);

  // Form states
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [scope, setScope] = useState('global');
  const [isSystem, setIsSystem] = useState(false);

  // Role permissions
  const [rolePermissions, setRolePermissions] = useState<string[]>([]);
  const [allPermissions, setAllPermissions] = useState<PermissionDto[]>([]);
  const [addPermissionId, setAddPermissionId] = useState('');

  const loadRoles = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<RoleDto[]>('/api/v1/identity/roles');
      setRoles(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load roles');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadRoles();
  }, [loadRoles]);

  const loadRolePermissions = async (role: RoleDto) => {
    try {
      const [keys, available] = await Promise.all([
        apiFetch<string[]>(`/api/v1/identity/roles/${role.id}/permissions`),
        apiFetch<PermissionDto[]>('/api/v1/identity/permissions'),
      ]);
      setRolePermissions(keys);
      setAllPermissions(available);
    } catch (err) {
      alert('Failed to load role permissions: ' + (err instanceof Error ? err.message : 'Unknown error'));
    }
  };

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await apiFetch('/api/v1/identity/roles', {
        method: 'POST',
        body: JSON.stringify({ name, description, scope, isSystem }),
      });
      setActiveModal(null);
      setName('');
      setDescription('');
      loadRoles();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Failed to create role'));
    }
  };

  const handleEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedRole) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}`, {
        method: 'PUT',
        body: JSON.stringify({
          name,
          description,
          expectedRowVersion: selectedRole.rowVersion,
        }),
      });
      setActiveModal(null);
      loadRoles();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        alert('Conflict: Dữ liệu Role đã bị thay đổi bởi thao tác khác. Đang tải lại...');
        loadRoles();
      } else {
        alert('Error: ' + (err instanceof Error ? err.message : 'Failed to update role'));
      }
    }
  };

  const handleDelete = async (role: RoleDto) => {
    if (!confirm(`Delete role ${role.name}?`)) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${role.id}`, { method: 'DELETE' });
      loadRoles();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Delete failed'));
    }
  };

  const handleAddPermission = async () => {
    if (!selectedRole || !addPermissionId) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId: addPermissionId }),
      });
      setAddPermissionId('');
      loadRolePermissions(selectedRole);
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Add permission failed'));
    }
  };

  const handleRemovePermission = async (permKey: string) => {
    if (!selectedRole) return;
    const targetPerm = allPermissions.find((p) => p.key === permKey);
    if (!targetPerm) return;
    try {
      await apiFetch(`/api/v1/identity/roles/${selectedRole.id}/permissions/${targetPerm.id}`, { method: 'DELETE' });
      loadRolePermissions(selectedRole);
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Remove permission failed'));
    }
  };

  return (
    <div>
      <div className="page-header">
        <h2 className="page-title">Role Management</h2>
        <button
          className="btn btn-primary"
          onClick={() => {
            setName('');
            setDescription('');
            setScope('global');
            setIsSystem(false);
            setActiveModal('create');
          }}
        >
          ➕ Create Role
        </button>
      </div>

      {error && (
        <div style={{ background: 'rgba(239, 68, 68, 0.2)', border: '1px solid #f87171', padding: '1rem', borderRadius: '8px', color: '#f87171', marginBottom: '1rem' }}>
          {error}
        </div>
      )}

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        {loading ? (
          <div style={{ padding: '2rem', textAlign: 'center', color: 'var(--text-muted)' }}>Loading roles...</div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Role Name</th>
                <th>Scope</th>
                <th>System Role</th>
                <th>Version</th>
                <th>Description</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {roles.map((r) => (
                <tr key={r.id}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{r.name}</div>
                  </td>
                  <td>
                    <span className="badge badge-active">{r.scope}</span>
                  </td>
                  <td>{r.isSystem ? 'Yes' : 'No'}</td>
                  <td>v{r.permissionVersion}</td>
                  <td style={{ color: 'var(--text-muted)' }}>{r.description || '—'}</td>
                  <td>
                    <div style={{ display: 'flex', gap: '0.4rem' }}>
                      <button
                        className="btn btn-secondary"
                        style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
                        onClick={() => {
                          setSelectedRole(r);
                          setName(r.name);
                          setDescription(r.description || '');
                          setActiveModal('edit');
                        }}
                      >
                        ✏️ Edit
                      </button>

                      <button
                        className="btn btn-secondary"
                        style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
                        onClick={() => {
                          setSelectedRole(r);
                          loadRolePermissions(r);
                          setActiveModal('permissions');
                        }}
                      >
                        🔑 Permissions
                      </button>

                      {!r.isSystem && (
                        <button
                          className="btn btn-danger"
                          style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
                          onClick={() => handleDelete(r)}
                        >
                          🗑️ Delete
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {/* Create Role Modal */}
      {activeModal === 'create' && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Create Role</h3>
            <form onSubmit={handleCreate}>
              <div className="form-group">
                <label className="form-label">Role Name</label>
                <input className="form-input" value={name} onChange={(e) => setName(e.target.value)} required placeholder="e.g. organizer_admin" />
              </div>
              <div className="form-group">
                <label className="form-label">Description</label>
                <input className="form-input" value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Role description" />
              </div>
              <div className="form-group">
                <label className="form-label">Scope</label>
                <select className="form-select" value={scope} onChange={(e) => setScope(e.target.value)}>
                  <option value="global">global</option>
                  <option value="organization">organization</option>
                </select>
              </div>
              <div className="form-group" style={{ display: 'flex', gap: '0.5rem', alignItems: 'center' }}>
                <input type="checkbox" id="isSystem" checked={isSystem} onChange={(e) => setIsSystem(e.target.checked)} />
                <label htmlFor="isSystem" style={{ fontSize: '0.85rem' }}>System Role</label>
              </div>

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Create Role</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Edit Role Modal */}
      {activeModal === 'edit' && selectedRole && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Edit Role ({selectedRole.name})</h3>
            <form onSubmit={handleEdit}>
              <div className="form-group">
                <label className="form-label">Role Name</label>
                <input className="form-input" value={name} onChange={(e) => setName(e.target.value)} required />
              </div>
              <div className="form-group">
                <label className="form-label">Description</label>
                <input className="form-input" value={description} onChange={(e) => setDescription(e.target.value)} />
              </div>

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Save Changes</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Role Permissions Manager Modal */}
      {activeModal === 'permissions' && selectedRole && (
        <div className="modal-backdrop">
          <div className="modal" style={{ maxWidth: '600px' }}>
            <h3>Permissions for Role: {selectedRole.name}</h3>

            <div style={{ display: 'flex', gap: '0.5rem', marginBottom: '1.5rem' }}>
              <select className="form-select" value={addPermissionId} onChange={(e) => setAddPermissionId(e.target.value)}>
                <option value="">Select Permission to Add...</option>
                {allPermissions.map((p) => (
                  <option key={p.id} value={p.id}>{p.key} ({p.scope})</option>
                ))}
              </select>
              <button className="btn btn-primary" onClick={handleAddPermission}>Add</button>
            </div>

            <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap' }}>
              {rolePermissions.length === 0 ? (
                <span style={{ color: 'var(--text-dim)', fontSize: '0.85rem' }}>No permissions assigned to this role</span>
              ) : (
                rolePermissions.map((permKey) => (
                  <span key={permKey} className="badge badge-active" style={{ display: 'flex', gap: '0.4rem', alignItems: 'center', padding: '0.4rem 0.7rem' }}>
                    {permKey}
                    <span style={{ cursor: 'pointer', fontWeight: 700 }} onClick={() => handleRemovePermission(permKey)}>×</span>
                  </span>
                ))
              )}
            </div>

            <div style={{ display: 'flex', justifyContent: 'flex-end', marginTop: '1.5rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>Close</button>
            </div>
          </div>
        </div>
      )}
    </div>
  );
}
