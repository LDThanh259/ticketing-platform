import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { Card } from '../../components/card/Card';
import { MiniStatistics } from '../../components/card/MiniStatistics';
import { IconBox } from '../../components/icons/IconBox';
import { InputField } from '../../components/fields/InputField';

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
  const [query, setQuery] = useState('');
  const [scopeFilter, setScopeFilter] = useState('all');

  const [key, setKey] = useState('');
  const [module, setModule] = useState('identity');
  const [scope, setScope] = useState('both');
  const [description, setDescription] = useState('');

  const loadPermissions = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setPermissions(await apiFetch<PermissionDto[]>('/api/v1/identity/permissions'));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load permissions');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPermissions();
  }, [loadPermissions]);

  const permissionGroups = useMemo(() => {
    const term = query.trim().toLocaleLowerCase('vi-VN');
    const groups = new Map<string, Map<string, PermissionDto[]>>();

    for (const permission of permissions) {
      if (scopeFilter !== 'all' && permission.scope !== scopeFilter) continue;
      if (term && ![permission.key, permission.module, permission.scope, permission.description]
        .some((value) => value?.toLocaleLowerCase('vi-VN').includes(term))) continue;

      const scopes = groups.get(permission.module) ?? new Map<string, PermissionDto[]>();
      const items = scopes.get(permission.scope) ?? [];
      items.push(permission);
      scopes.set(permission.scope, items);
      groups.set(permission.module, scopes);
    }

    return [...groups.entries()]
      .sort(([left], [right]) => left.localeCompare(right))
      .map(([moduleName, scopes]) => [
        moduleName,
        [...scopes.entries()]
          .sort(([left], [right]) => left.localeCompare(right))
          .map(([scopeName, items]) => [scopeName, items.sort((left, right) => left.key.localeCompare(right.key))] as const),
      ] as const);
  }, [permissions, query, scopeFilter]);

  const handleCreate = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    try {
      await apiFetch('/api/v1/identity/permissions', {
        method: 'POST',
        body: JSON.stringify({ key, module, scope, description }),
      });
      setShowCreateModal(false);
      setKey('');
      setDescription('');
      setModule('identity');
      setScope('both');
      setError(null);
      await loadPermissions();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to create permission');
    }
  };

  const modules = new Set(permissions.map((permission) => permission.module)).size;
  const scopes = new Set(permissions.map((permission) => permission.scope)).size;

  return (
    <div className="admin-page-stack">
      <div className="page-header">
        <div>
          <h2 className="page-title">Permission Catalog</h2>
          <p className="page-subtitle">Xem quyền theo module và scope dưới dạng cây trực quan.</p>
        </div>
        <button className="btn btn-primary" type="button" onClick={() => setShowCreateModal(true)}>
          ➕ Tạo permission
        </button>
      </div>

      <div className="stat-grid">
        <MiniStatistics name="Tổng permissions" value={permissions.length.toLocaleString()} startContent={<IconBox>🔑</IconBox>} />
        <MiniStatistics name="Modules" value={modules.toLocaleString()} startContent={<IconBox>🧩</IconBox>} />
        <MiniStatistics name="Scopes" value={scopes.toLocaleString()} startContent={<IconBox>🌐</IconBox>} />
      </div>

      {error && <div className="ui-error-banner" role="alert">{error}</div>}

      <Card className="admin-tree-card">
        <div className="admin-tree-toolbar">
          <InputField
            label="Tìm permission"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
            placeholder="Nhập key, module, scope hoặc mô tả…"
          />
          <label className="form-group" htmlFor="permission-scope-filter">
            <span className="form-label">Scope</span>
            <select
              id="permission-scope-filter"
              className="form-select"
              value={scopeFilter}
              onChange={(event) => setScopeFilter(event.target.value)}
            >
              <option value="all">Tất cả scope</option>
              <option value="global">global</option>
              <option value="organization">organization</option>
              <option value="both">both</option>
            </select>
          </label>
          <span className="admin-tree-result-count">{permissions.length} quyền</span>
        </div>

        {loading ? (
          <div className="admin-tree-empty">Đang tải cây permission…</div>
        ) : permissionGroups.length === 0 ? (
          <div className="admin-tree-empty">Không có permission phù hợp bộ lọc.</div>
        ) : (
          <div className="admin-tree" role="tree" aria-label="Cây permission">
            {permissionGroups.map(([moduleName, scopesByModule]) => {
              const moduleCount = scopesByModule.reduce((total, [, items]) => total + items.length, 0);
              return (
                <details className="admin-tree-module" key={moduleName} open>
                  <summary className="admin-tree-node admin-tree-module-node">
                    <span className="admin-tree-chevron" aria-hidden="true">▾</span>
                    <span className="admin-tree-icon" aria-hidden="true">▦</span>
                    <span className="admin-tree-label">{moduleName}</span>
                    <span className="admin-tree-count">{moduleCount} quyền</span>
                  </summary>
                  <div className="admin-tree-children">
                    {scopesByModule.map(([scopeName, items]) => (
                      <details className="admin-tree-scope" key={scopeName} open>
                        <summary className="admin-tree-node admin-tree-scope-node">
                          <span className="admin-tree-chevron" aria-hidden="true">▾</span>
                          <span className="admin-tree-icon" aria-hidden="true">◈</span>
                          <span className="admin-tree-label">{scopeName}</span>
                          <span className="admin-tree-count">{items.length} quyền</span>
                        </summary>
                        <ul className="admin-tree-list">
                          {items.map((permission) => (
                            <li className="admin-tree-leaf" key={permission.id} role="treeitem">
                              <span className="admin-tree-leaf-icon" aria-hidden="true">🔑</span>
                              <div className="admin-tree-leaf-copy">
                                <code className="admin-tree-key">{permission.key}</code>
                                {permission.description && <span>{permission.description}</span>}
                              </div>
                              <span className="admin-tree-scope-badge">{permission.scope}</span>
                            </li>
                          ))}
                        </ul>
                      </details>
                    ))}
                  </div>
                </details>
              );
            })}
          </div>
        )}
      </Card>

      {showCreateModal && (
        <div className="modal-backdrop">
          <div className="modal" role="dialog" aria-modal="true" aria-labelledby="create-permission-title">
            <h3 id="create-permission-title">Tạo permission</h3>
            <form onSubmit={handleCreate}>
              <InputField
                label="Permission Key"
                value={key}
                onChange={(event) => setKey(event.target.value)}
                required
                placeholder="e.g. identity.users.read.global"
              />
              <InputField
                label="Module"
                value={module}
                onChange={(event) => setModule(event.target.value)}
                required
                placeholder="e.g. identity"
              />
              <div className="form-group">
                <label className="form-label" htmlFor="perm-scope">Scope</label>
                <select id="perm-scope" className="form-select" value={scope} onChange={(event) => setScope(event.target.value)}>
                  <option value="global">global</option>
                  <option value="organization">organization</option>
                  <option value="both">both</option>
                </select>
              </div>
              <InputField
                label="Description"
                value={description}
                onChange={(event) => setDescription(event.target.value)}
                placeholder="Mô tả quyền này cấp"
              />
              <div className="modal-actions">
                <button type="button" className="btn btn-secondary" onClick={() => setShowCreateModal(false)}>Hủy</button>
                <button type="submit" className="btn btn-primary">Tạo permission</button>
              </div>
            </form>
          </div>
        </div>
      )}
    </div>
  );
}
