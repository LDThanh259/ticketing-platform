import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { ApiError } from '../../shared/auth';

export interface UserDto {
  id: string;
  email: string;
  displayName: string;
  status: 'active' | 'locked' | 'banned' | 'disabled';
  lockedUntil?: string;
  lastLoginAt?: string;
  failedLoginCount: number;
  rowVersion: number;
  createdAt: string;
}

export interface UserRoleAssignment {
  userId: string;
  roleId: string;
  roleName: string;
  orgId?: string;
}

export interface UserPermissionAssignment {
  userId: string;
  permissionId: string;
  permissionKey: string;
  effect: 'allow' | 'deny';
  orgId?: string;
}

export function UsersPage() {
  const [users, setUsers] = useState<UserDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [selectedUser, setSelectedUser] = useState<UserDto | null>(null);

  // Action Modals
  const [activeModal, setActiveModal] = useState<'edit' | 'lock' | 'ban' | 'disable' | 'assignments' | null>(null);
  const [lockMinutes, setLockMinutes] = useState(30);
  const [reason, setReason] = useState('');
  const [editDisplayName, setEditDisplayName] = useState('');
  const [editEmail, setEditEmail] = useState('');

  // Assignments
  const [userRoles, setUserRoles] = useState<UserRoleAssignment[]>([]);
  const [userPermissions, setUserPermissions] = useState<UserPermissionAssignment[]>([]);
  const [allRoles, setAllRoles] = useState<{ id: string; name: string }[]>([]);
  const [allPermissions, setAllPermissions] = useState<{ id: string; key: string }[]>([]);
  const [assignRoleId, setAssignRoleId] = useState('');
  const [assignPermId, setAssignPermId] = useState('');
  const [assignPermEffect, setAssignPermEffect] = useState<'allow' | 'deny'>('allow');

  const loadUsers = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<UserDto[]>('/api/v1/identity/users');
      setUsers(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load users');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadUsers();
  }, [loadUsers]);

  const loadAssignments = async (user: UserDto) => {
    try {
      const [roles, perms, availableRoles, availablePerms] = await Promise.all([
        apiFetch<UserRoleAssignment[]>(`/api/v1/identity/users/${user.id}/roles`),
        apiFetch<UserPermissionAssignment[]>(`/api/v1/identity/users/${user.id}/permissions`),
        apiFetch<{ id: string; name: string }[]>('/api/v1/identity/roles?scope=global'),
        apiFetch<{ id: string; key: string }[]>('/api/v1/identity/permissions'),
      ]);
      setUserRoles(roles);
      setUserPermissions(perms);
      setAllRoles(availableRoles);
      setAllPermissions(availablePerms);
    } catch (err) {
      alert('Failed to load assignments: ' + (err instanceof Error ? err.message : 'Unknown error'));
    }
  };

  const handleEdit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}`, {
        method: 'PATCH',
        body: JSON.stringify({
          displayName: editDisplayName,
          email: editEmail,
          expectedRowVersion: selectedUser.rowVersion,
        }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) {
        alert('Conflict: Dữ liệu User đã bị thay đổi bởi thao tác khác. Đang tải lại...');
        loadUsers();
      } else {
        alert('Error: ' + (err instanceof Error ? err.message : 'Failed to edit user'));
      }
    }
  };

  const handleLock = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/lock`, {
        method: 'POST',
        body: JSON.stringify({ durationMinutes: lockMinutes, reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Lock failed');
    }
  };

  const handleUnlock = async (user: UserDto) => {
    if (!confirm(`Unlock user ${user.email}?`)) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unlock`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Unlock failed');
    }
  };

  const handleBan = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/ban`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Ban failed');
    }
  };

  const handleUnban = async (user: UserDto) => {
    if (!confirm(`Unban user ${user.email}?`)) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/unban`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Unban failed');
    }
  };

  const handleDisable = async () => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/disable`, {
        method: 'POST',
        body: JSON.stringify({ reason }),
      });
      setActiveModal(null);
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Disable failed');
    }
  };

  const handleEnable = async (user: UserDto) => {
    if (!confirm(`Enable user ${user.email}?`)) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/enable`, { method: 'POST' });
      loadUsers();
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Enable failed');
    }
  };

  const handleRevokeSessions = async (user: UserDto) => {
    if (!confirm(`Revoke all active sessions for ${user.email}?`)) return;
    try {
      await apiFetch(`/api/v1/identity/users/${user.id}/revoke-sessions`, { method: 'POST' });
      alert(`Sessions revoked for ${user.email}`);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Revoke failed');
    }
  };

  const handleAssignRole = async () => {
    if (!selectedUser || !assignRoleId) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/roles`, {
        method: 'POST',
        body: JSON.stringify({ roleId: assignRoleId }),
      });
      setAssignRoleId('');
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Assign role failed');
    }
  };

  const handleRemoveRole = async (roleId: string) => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/roles/${roleId}`, { method: 'DELETE' });
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Remove role failed');
    }
  };

  const handleAssignPermission = async () => {
    if (!selectedUser || !assignPermId) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId: assignPermId, effect: assignPermEffect }),
      });
      setAssignPermId('');
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Assign permission failed');
    }
  };

  const handleRemovePermission = async (permissionId: string) => {
    if (!selectedUser) return;
    try {
      await apiFetch(`/api/v1/identity/users/${selectedUser.id}/permissions/${permissionId}`, { method: 'DELETE' });
      loadAssignments(selectedUser);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Remove permission failed');
    }
  };

  const getStatusBadge = (user: UserDto) => {
    switch (user.status) {
      case 'active': return <span className="badge badge-active">Active</span>;
      case 'locked': return <span className="badge badge-locked">Locked</span>;
      case 'banned': return <span className="badge badge-banned">Banned</span>;
      case 'disabled': return <span className="badge badge-disabled">Disabled</span>;
    }
  };

  return (
    <div>
      <div className="page-header">
        <h2 className="page-title">User Management</h2>
        <button className="btn btn-secondary" onClick={loadUsers}>
          🔄 Refresh List
        </button>
      </div>

      {error && (
        <div style={{ background: 'rgba(239, 68, 68, 0.2)', border: '1px solid #f87171', padding: '1rem', borderRadius: '8px', color: '#f87171', marginBottom: '1rem' }}>
          {error}
        </div>
      )}

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        {loading ? (
          <div style={{ padding: '2rem', textAlign: 'center', color: 'var(--text-muted)' }}>Loading users...</div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>User</th>
                <th>Status</th>
                <th>Failed Logins</th>
                <th>Last Login</th>
                <th>Created</th>
                <th>Actions</th>
              </tr>
            </thead>
            <tbody>
              {users.map((u) => (
                <tr key={u.id}>
                  <td>
                    <div style={{ fontWeight: 600 }}>{u.displayName || 'No Name'}</div>
                    <div style={{ fontSize: '0.8rem', color: 'var(--text-muted)' }}>{u.email}</div>
                  </td>
                  <td>
                    {getStatusBadge(u)}
                    {u.lockedUntil && (
                      <div style={{ fontSize: '0.75rem', color: 'var(--text-dim)', marginTop: '0.2rem' }}>
                        Until: {new Date(u.lockedUntil).toLocaleTimeString()}
                      </div>
                    )}
                  </td>
                  <td>{u.failedLoginCount}</td>
                  <td>{u.lastLoginAt ? new Date(u.lastLoginAt).toLocaleString() : 'Never'}</td>
                  <td>{new Date(u.createdAt).toLocaleDateString()}</td>
                  <td>
                    <div style={{ display: 'flex', gap: '0.4rem', flexWrap: 'wrap' }}>
                      <button
                        className="btn btn-secondary"
                        style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
                        onClick={() => {
                          setSelectedUser(u);
                          setEditDisplayName(u.displayName);
                          setEditEmail(u.email);
                          setActiveModal('edit');
                        }}
                      >
                        ✏️ Edit
                      </button>

                      <button
                        className="btn btn-secondary"
                        style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }}
                        onClick={() => {
                          setSelectedUser(u);
                          loadAssignments(u);
                          setActiveModal('assignments');
                        }}
                      >
                        🛡️ Assignments
                      </button>

                      {u.status === 'locked' ? (
                        <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => handleUnlock(u)}>🔓 Unlock</button>
                      ) : (
                        <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => { setSelectedUser(u); setActiveModal('lock'); }}>🔒 Lock</button>
                      )}

                      {u.status === 'banned' ? (
                        <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => handleUnban(u)}>🟢 Unban</button>
                      ) : (
                        <button className="btn btn-danger" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => { setSelectedUser(u); setActiveModal('ban'); }}>🚫 Ban</button>
                      )}

                      {u.status === 'disabled' ? (
                        <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => handleEnable(u)}>⚡ Enable</button>
                      ) : (
                        <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => { setSelectedUser(u); setActiveModal('disable'); }}>⛔ Disable</button>
                      )}

                      <button className="btn btn-secondary" style={{ padding: '0.3rem 0.6rem', fontSize: '0.8rem' }} onClick={() => handleRevokeSessions(u)}>🚪 Revoke</button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {/* Edit User Modal */}
      {activeModal === 'edit' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Edit User Profile</h3>
            <form onSubmit={handleEdit}>
              <div className="form-group">
                <label className="form-label">Display Name</label>
                <input className="form-input" value={editDisplayName} onChange={(e) => setEditDisplayName(e.target.value)} required />
              </div>
              <div className="form-group">
                <label className="form-label">Email</label>
                <input className="form-input" type="email" value={editEmail} onChange={(e) => setEditEmail(e.target.value)} required />
              </div>
              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Save Changes</button>
              </div>
            </form>
          </div>
        </div>
      )}

      {/* Lock User Modal */}
      {activeModal === 'lock' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Lock User ({selectedUser.email})</h3>
            <div className="form-group">
              <label className="form-label">Lock Duration (Minutes)</label>
              <input className="form-input" type="number" value={lockMinutes} onChange={(e) => setLockMinutes(Number(e.target.value))} min={1} />
            </div>
            <div className="form-group">
              <label className="form-label">Reason</label>
              <input className="form-input" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Suspicious activity" />
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
              <button className="btn btn-primary" onClick={handleLock}>Lock User</button>
            </div>
          </div>
        </div>
      )}

      {/* Ban User Modal */}
      {activeModal === 'ban' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Ban User ({selectedUser.email})</h3>
            <div className="form-group">
              <label className="form-label">Reason</label>
              <input className="form-input" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Policy violation" />
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
              <button className="btn btn-danger" onClick={handleBan}>Ban User</button>
            </div>
          </div>
        </div>
      )}

      {/* Disable User Modal */}
      {activeModal === 'disable' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Disable User ({selectedUser.email})</h3>
            <div className="form-group">
              <label className="form-label">Reason</label>
              <input className="form-input" value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Account inactive" />
            </div>
            <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
              <button className="btn btn-secondary" onClick={() => setActiveModal(null)}>Cancel</button>
              <button className="btn btn-secondary" onClick={handleDisable}>Disable Account</button>
            </div>
          </div>
        </div>
      )}

      {/* User Assignments Modal */}
      {activeModal === 'assignments' && selectedUser && (
        <div className="modal-backdrop">
          <div className="modal" style={{ maxWidth: '650px' }}>
            <h3>Global Assignments for {selectedUser.email}</h3>

            <div style={{ marginBottom: '1.5rem' }}>
              <h4>Global Roles</h4>
              <div style={{ display: 'flex', gap: '0.5rem', marginBottom: '1rem' }}>
                <select className="form-select" value={assignRoleId} onChange={(e) => setAssignRoleId(e.target.value)}>
                  <option value="">Select Role to Assign...</option>
                  {allRoles.map((r) => (
                    <option key={r.id} value={r.id}>{r.name}</option>
                  ))}
                </select>
                <button className="btn btn-primary" onClick={handleAssignRole}>Assign</button>
              </div>

              <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap' }}>
                {userRoles.length === 0 ? (
                  <span style={{ color: 'var(--text-dim)', fontSize: '0.85rem' }}>No global roles assigned</span>
                ) : (
                  userRoles.map((ur) => (
                    <span key={ur.roleId} className="badge badge-active" style={{ display: 'flex', gap: '0.4rem', alignItems: 'center' }}>
                      {ur.roleName}
                      <span style={{ cursor: 'pointer', fontWeight: 700 }} onClick={() => handleRemoveRole(ur.roleId)}>×</span>
                    </span>
                  ))
                )}
              </div>
            </div>

            <div>
              <h4>Global Permission Overrides</h4>
              <div style={{ display: 'flex', gap: '0.5rem', marginBottom: '1rem' }}>
                <select className="form-select" value={assignPermId} onChange={(e) => setAssignPermId(e.target.value)}>
                  <option value="">Select Permission...</option>
                  {allPermissions.map((p) => (
                    <option key={p.id} value={p.id}>{p.key}</option>
                  ))}
                </select>
                <select className="form-select" style={{ width: '120px' }} value={assignPermEffect} onChange={(e) => setAssignPermEffect(e.target.value as 'allow' | 'deny')}>
                  <option value="allow">ALLOW</option>
                  <option value="deny">DENY</option>
                </select>
                <button className="btn btn-primary" onClick={handleAssignPermission}>Add Override</button>
              </div>

              <div style={{ display: 'flex', gap: '0.5rem', flexWrap: 'wrap' }}>
                {userPermissions.length === 0 ? (
                  <span style={{ color: 'var(--text-dim)', fontSize: '0.85rem' }}>No permission overrides</span>
                ) : (
                  userPermissions.map((up) => (
                    <span key={up.permissionId} className={`badge ${up.effect === 'allow' ? 'badge-active' : 'badge-banned'}`} style={{ display: 'flex', gap: '0.4rem', alignItems: 'center' }}>
                      {up.permissionKey} ({up.effect.toUpperCase()})
                      <span style={{ cursor: 'pointer', fontWeight: 700 }} onClick={() => handleRemovePermission(up.permissionId)}>×</span>
                    </span>
                  ))
                )}
              </div>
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
