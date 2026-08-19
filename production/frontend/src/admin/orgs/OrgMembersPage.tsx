import { useEffect, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import type { UserDto, UserRoleAssignment, UserPermissionAssignment } from '../users/UsersPage';
import { Card } from '../../components/card/Card';
import { InputField } from '../../components/fields/InputField';

export function OrgMembersPage() {
  const [orgId, setOrgId] = useState('');
  const [selectedUserId, setSelectedUserId] = useState('');
  const [allUsers, setAllUsers] = useState<UserDto[]>([]);

  const [memberRoles, setMemberRoles] = useState<UserRoleAssignment[]>([]);
  const [memberPermissions, setMemberPermissions] = useState<UserPermissionAssignment[]>([]);
  const [orgRoles, setOrgRoles] = useState<{ id: string; name: string }[]>([]);
  const [allPermissions, setAllPermissions] = useState<{ id: string; key: string }[]>([]);

  const [assignRoleId, setAssignRoleId] = useState('');
  const [assignPermId, setAssignPermId] = useState('');
  const [assignPermEffect, setAssignPermEffect] = useState<'allow' | 'deny'>('allow');

  useEffect(() => {
    // Load reference lists
    apiFetch<UserDto[]>('/api/v1/identity/users')
      .then(setAllUsers)
      .catch(() => {});
    apiFetch<{ id: string; name: string }[]>('/api/v1/identity/roles?scope=organization')
      .then(setOrgRoles)
      .catch(() => {});
    apiFetch<{ id: string; key: string }[]>('/api/v1/identity/permissions')
      .then(setAllPermissions)
      .catch(() => {});
  }, []);

  const loadMemberAssignments = async () => {
    if (!orgId || !selectedUserId) return;
    try {
      const [roles, perms] = await Promise.all([
        apiFetch<UserRoleAssignment[]>(`/api/v1/orgs/${orgId}/members/${selectedUserId}/roles`),
        apiFetch<UserPermissionAssignment[]>(
          `/api/v1/orgs/${orgId}/members/${selectedUserId}/permissions`
        ),
      ]);
      setMemberRoles(roles);
      setMemberPermissions(perms);
    } catch (err) {
      alert(
        'Failed to load org member assignments: ' +
          (err instanceof Error ? err.message : 'Unknown error')
      );
    }
  };

  const handleAssignRole = async () => {
    if (!orgId || !selectedUserId || !assignRoleId) return;
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/roles`, {
        method: 'POST',
        body: JSON.stringify({ roleId: assignRoleId }),
      });
      setAssignRoleId('');
      loadMemberAssignments();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Assign org role failed'));
    }
  };

  const handleRemoveRole = async (roleId: string) => {
    if (!orgId || !selectedUserId) return;
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/roles/${roleId}`, {
        method: 'DELETE',
      });
      loadMemberAssignments();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Remove org role failed'));
    }
  };

  const handleAssignPermission = async () => {
    if (!orgId || !selectedUserId || !assignPermId) return;
    try {
      await apiFetch(`/api/v1/orgs/${orgId}/members/${selectedUserId}/permissions`, {
        method: 'POST',
        body: JSON.stringify({ permissionId: assignPermId, effect: assignPermEffect }),
      });
      setAssignPermId('');
      loadMemberAssignments();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Assign org permission failed'));
    }
  };

  const handleRemovePermission = async (permissionId: string) => {
    if (!orgId || !selectedUserId) return;
    try {
      await apiFetch(
        `/api/v1/orgs/${orgId}/members/${selectedUserId}/permissions/${permissionId}`,
        { method: 'DELETE' }
      );
      loadMemberAssignments();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Remove org permission failed'));
    }
  };

  return (
    <div>
      <div className="page-header">
        <h2 className="page-title">Org-Scoped Member Assignments</h2>
      </div>

      <Card>
        <h3 className="card-heading">1. Select Organization & User</h3>
        <div className="filter-row">
          <InputField
            label="Organization ID (GUID)"
            value={orgId}
            onChange={(e) => setOrgId(e.target.value)}
            placeholder="e.g. 00000000-0000-0000-0000-000000000001"
          />

          <div className="form-group" style={{ margin: 0 }}>
            <label className="form-label" htmlFor="org-member-user">
              Select User Member
            </label>
            <select
              id="org-member-user"
              className="form-select"
              value={selectedUserId}
              onChange={(e) => setSelectedUserId(e.target.value)}
            >
              <option value="">Select User...</option>
              {allUsers.map((u) => (
                <option key={u.id} value={u.id}>
                  {u.displayName || u.email} ({u.email})
                </option>
              ))}
            </select>
          </div>

          <button
            className="btn btn-primary"
            onClick={loadMemberAssignments}
            disabled={!orgId || !selectedUserId}
          >
            Load Assignments
          </button>
        </div>
      </Card>

      {orgId && selectedUserId && (
        <div className="org-grid">
          {/* Org Roles Card */}
          <Card>
            <h3 className="card-heading">Org-Scoped Roles</h3>
            <div className="filter-row" style={{ marginBottom: '1rem' }}>
              <select
                className="form-select"
                value={assignRoleId}
                onChange={(e) => setAssignRoleId(e.target.value)}
              >
                <option value="">Select Org Role...</option>
                {orgRoles.map((r) => (
                  <option key={r.id} value={r.id}>
                    {r.name}
                  </option>
                ))}
              </select>
              <button className="btn btn-primary" onClick={handleAssignRole}>
                Assign
              </button>
            </div>

            <div className="badge-list">
              {memberRoles.length === 0 ? (
                <span className="empty-hint">No org roles assigned</span>
              ) : (
                memberRoles.map((ur) => (
                  <span
                    key={ur.roleId}
                    className="badge badge-active badge-removable"
                    onClick={() => handleRemoveRole(ur.roleId)}
                  >
                    {ur.roleName} <span aria-hidden="true">×</span>
                  </span>
                ))
              )}
            </div>
          </Card>

          {/* Org Permission Overrides Card */}
          <Card>
            <h3 className="card-heading">Org-Scoped Permission Overrides</h3>
            <div className="filter-row" style={{ marginBottom: '1rem' }}>
              <select
                className="form-select"
                value={assignPermId}
                onChange={(e) => setAssignPermId(e.target.value)}
              >
                <option value="">Select Permission...</option>
                {allPermissions.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.key}
                  </option>
                ))}
              </select>
              <select
                className="form-select"
                style={{ width: '110px' }}
                value={assignPermEffect}
                onChange={(e) => setAssignPermEffect(e.target.value as 'allow' | 'deny')}
              >
                <option value="allow">ALLOW</option>
                <option value="deny">DENY</option>
              </select>
              <button className="btn btn-primary" onClick={handleAssignPermission}>
                Add
              </button>
            </div>

            <div className="badge-list">
              {memberPermissions.length === 0 ? (
                <span className="empty-hint">No org permission overrides</span>
              ) : (
                memberPermissions.map((up) => (
                  <span
                    key={up.permissionId}
                    className={`badge ${up.effect === 'allow' ? 'badge-active' : 'badge-banned'} badge-removable`}
                    onClick={() => handleRemovePermission(up.permissionId)}
                  >
                    {up.permissionKey} ({up.effect.toUpperCase()}) <span aria-hidden="true">×</span>
                  </span>
                ))
              )}
            </div>
          </Card>
        </div>
      )}
    </div>
  );
}
