import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
import { InputField } from '../../components/fields/InputField';
import { DataTable } from '../../components/dataDisplay/DataTable';
import type { DataTableColumn } from '../../components/dataDisplay/DataTable';

export interface PermissionDto {
  id: string;
  key: string;
  module: string;
  scope: string;
  description?: string;
  createdAt: string;
}

export function PermissionsPage() {
  const [permissions, setPermissions] = useState<PermissionDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [showCreateModal, setShowCreateModal] = useState(false);

  // Form state
  const [key, setKey] = useState('');
  const [module, setModule] = useState('identity');
  const [scope, setScope] = useState('both');
  const [description, setDescription] = useState('');

  const loadPermissions = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const data = await apiFetch<PermissionDto[]>('/api/v1/identity/permissions');
      setPermissions(data);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load permissions');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    loadPermissions();
  }, [loadPermissions]);

  const handleCreate = async (e: React.FormEvent) => {
    e.preventDefault();
    try {
      await apiFetch('/api/v1/identity/permissions', {
        method: 'POST',
        body: JSON.stringify({ key, module, scope, description }),
      });
      setShowCreateModal(false);
      setKey('');
      setDescription('');
      loadPermissions();
    } catch (err) {
      alert('Error: ' + (err instanceof Error ? err.message : 'Failed to create permission'));
    }
  };

  const modules = new Set(permissions.map((p) => p.module)).size;
  const scopes = new Set(permissions.map((p) => p.scope)).size;

  const columns: DataTableColumn<PermissionDto>[] = [
    {
      key: 'key',
      header: 'Permission Key',
      render: (p) => <div style={{ fontWeight: 600, color: 'var(--accent-primary)' }}>{p.key}</div>,
    },
    {
      key: 'module',
      header: 'Module',
      render: (p) => <span className="badge badge-active">{p.module}</span>,
    },
    { key: 'scope', header: 'Scope', render: (p) => p.scope },
    {
      key: 'description',
      header: 'Description',
      render: (p) => <span style={{ color: 'var(--text-muted)' }}>{p.description || '—'}</span>,
    },
    {
      key: 'createdAt',
      header: 'Created At',
      render: (p) => new Date(p.createdAt).toLocaleDateString(),
    },
  ];

  return (
    <div>
      <div className="stat-grid">
        <MiniStatistics
          name="Total Permissions"
          value={permissions.length.toLocaleString()}
          startContent={<IconBox>🔑</IconBox>}
        />
        <MiniStatistics
          name="Modules"
          value={modules.toLocaleString()}
          startContent={<IconBox>🧩</IconBox>}
        />
        <MiniStatistics
          name="Scopes"
          value={scopes.toLocaleString()}
          startContent={<IconBox>🌐</IconBox>}
        />
      </div>

      {error && <div className="ui-error-banner">{error}</div>}

      <DataTable
        title="Permission Catalog"
        subtitle="Danh mục permissions toàn hệ thống"
        actions={
          <button className="btn btn-primary" onClick={() => setShowCreateModal(true)}>
            ➕ Create Permission
          </button>
        }
        columns={columns}
        rows={permissions}
        rowKey={(p) => p.id}
        loading={loading}
        loadingText="Loading permissions..."
        emptyMessage="No permissions found"
      />

      {showCreateModal && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Create Permission</h3>
            <form onSubmit={handleCreate}>
              <InputField
                label="Permission Key"
                value={key}
                onChange={(e) => setKey(e.target.value)}
                required
                placeholder="e.g. identity.users.read.global"
              />
              <InputField
                label="Module"
                value={module}
                onChange={(e) => setModule(e.target.value)}
                required
                placeholder="e.g. identity"
              />
              <div className="form-group">
                <label className="form-label" htmlFor="perm-scope">
                  Scope
                </label>
                <select
                  id="perm-scope"
                  className="form-select"
                  value={scope}
                  onChange={(e) => setScope(e.target.value)}
                >
                  <option value="global">global</option>
                  <option value="organization">organization</option>
                  <option value="both">both</option>
                </select>
              </div>
              <InputField
                label="Description"
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Description of what this permission grants"
              />

              <div
                style={{
                  display: 'flex',
                  justifyContent: 'flex-end',
                  gap: '0.5rem',
                  marginTop: '1.5rem',
                }}
              >
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setShowCreateModal(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary">
                  Create Permission
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
