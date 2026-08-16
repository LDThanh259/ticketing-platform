import React, { useEffect, useState, useCallback } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';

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

  return (
    <div>
      <div className="page-header">
        <h2 className="page-title">Permission Catalog</h2>
        <button className="btn btn-primary" onClick={() => setShowCreateModal(true)}>
          ➕ Create Permission
        </button>
      </div>

      {error && (
        <div style={{ background: 'rgba(239, 68, 68, 0.2)', border: '1px solid #f87171', padding: '1rem', borderRadius: '8px', color: '#f87171', marginBottom: '1rem' }}>
          {error}
        </div>
      )}

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        {loading ? (
          <div style={{ padding: '2rem', textAlign: 'center', color: 'var(--text-muted)' }}>Loading permissions...</div>
        ) : (
          <table className="data-table">
            <thead>
              <tr>
                <th>Permission Key</th>
                <th>Module</th>
                <th>Scope</th>
                <th>Description</th>
                <th>Created At</th>
              </tr>
            </thead>
            <tbody>
              {permissions.map((p) => (
                <tr key={p.id}>
                  <td>
                    <div style={{ fontWeight: 600, color: 'var(--accent-primary)' }}>{p.key}</div>
                  </td>
                  <td>
                    <span className="badge badge-active">{p.module}</span>
                  </td>
                  <td>{p.scope}</td>
                  <td style={{ color: 'var(--text-muted)' }}>{p.description || '—'}</td>
                  <td>{new Date(p.createdAt).toLocaleDateString()}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>

      {/* Create Permission Modal */}
      {showCreateModal && (
        <div className="modal-backdrop">
          <div className="modal">
            <h3>Create Permission</h3>
            <form onSubmit={handleCreate}>
              <div className="form-group">
                <label className="form-label">Permission Key</label>
                <input className="form-input" value={key} onChange={(e) => setKey(e.target.value)} required placeholder="e.g. identity.users.read.global" />
              </div>
              <div className="form-group">
                <label className="form-label">Module</label>
                <input className="form-input" value={module} onChange={(e) => setModule(e.target.value)} required placeholder="e.g. identity" />
              </div>
              <div className="form-group">
                <label className="form-label">Scope</label>
                <select className="form-select" value={scope} onChange={(e) => setScope(e.target.value)}>
                  <option value="global">global</option>
                  <option value="organization">organization</option>
                  <option value="both">both</option>
                </select>
              </div>
              <div className="form-group">
                <label className="form-label">Description</label>
                <input className="form-input" value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Description of what this permission grants" />
              </div>

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: '0.5rem', marginTop: '1.5rem' }}>
                <button type="button" className="btn btn-secondary" onClick={() => setShowCreateModal(false)}>Cancel</button>
                <button type="submit" className="btn btn-primary">Create Permission</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
