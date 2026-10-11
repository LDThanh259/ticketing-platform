import { useCallback, useEffect, useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Info, Plus, RefreshCw } from 'lucide-react';
import { apiFetch } from '../../shared/apiClient.v2';
import { InputField } from '../../components/fields/InputField';
import { identityScopeLabel } from '../identityLabels';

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
      if (
        term &&
        ![permission.key, permission.module, permission.scope, permission.description].some(
          (value) => value?.toLocaleLowerCase('vi-VN').includes(term)
        )
      )
        continue;

      const scopes = groups.get(permission.module) ?? new Map<string, PermissionDto[]>();
      const items = scopes.get(permission.scope) ?? [];
      items.push(permission);
      scopes.set(permission.scope, items);
      groups.set(permission.module, scopes);
    }

    return [...groups.entries()]
      .sort(([left], [right]) => left.localeCompare(right))
      .map(
        ([moduleName, scopes]) =>
          [
            moduleName,
            [...scopes.entries()]
              .sort(([left], [right]) => left.localeCompare(right))
              .map(
                ([scopeName, items]) =>
                  [
                    scopeName,
                    items.sort((left, right) => left.key.localeCompare(right.key)),
                  ] as const
              ),
          ] as const
      );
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
    <section className="t-stack" aria-labelledby="permissions-title">
      <div className="page-header">
        <div>
          <h2 className="page-title" id="permissions-title">
            Danh mục quyền
          </h2>
          <p className="page-subtitle">
            Xem quyền theo module và scope dưới dạng cây trực quan. Key là hợp đồng với backend —
            không hiển thị mã enum thô.
          </p>
        </div>
        <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
          <button
            className="btn btn-secondary"
            type="button"
            onClick={() => void loadPermissions()}
          >
            <RefreshCw className="t-ic t-ic-s" aria-hidden="true" />
            {loading ? 'Đang tải…' : 'Làm mới'}
          </button>
          <button className="btn btn-accent" type="button" onClick={() => setShowCreateModal(true)}>
            <Plus className="t-ic t-ic-s" aria-hidden="true" />
            Tạo quyền
          </button>
        </div>
      </div>

      <div className="t-kpis">
        <div className="t-kpi acc">
          <span className="t-kpi-l">Tổng quyền</span>
          <strong className="t-kpi-v">{permissions.length.toLocaleString()}</strong>
          <span className="t-kpi-d">Trong catalog</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Modules</span>
          <strong className="t-kpi-v">{modules.toLocaleString()}</strong>
          <span className="t-kpi-d">Nhóm chức năng</span>
        </div>
        <div className="t-kpi">
          <span className="t-kpi-l">Phạm vi</span>
          <strong className="t-kpi-v">{scopes.toLocaleString()}</strong>
          <span className="t-kpi-d">Phạm vi áp dụng</span>
        </div>
      </div>

      {error && (
        <div className="ui-error-banner" role="alert">
          {error}
        </div>
      )}

      <div className="t-filters">
        <div className="t-fcell">
          <label className="t-lab" htmlFor="permission-search">
            Tìm quyền
          </label>
          <input
            id="permission-search"
            className="form-input"
            type="search"
            value={query}
            onChange={(event) => setQuery(event.target.value)}
            placeholder="Nhập key, module, scope hoặc mô tả…"
            autoComplete="off"
          />
        </div>
        <div className="t-fcell">
          <label className="t-lab" htmlFor="permission-scope-filter">
            Phạm vi
          </label>
          <select
            id="permission-scope-filter"
            className="form-select"
            value={scopeFilter}
            onChange={(event) => setScopeFilter(event.target.value)}
          >
            <option value="all">Mọi phạm vi</option>
            <option value="global">Toàn hệ thống</option>
            <option value="organization">Tổ chức</option>
            <option value="both">Toàn hệ thống và tổ chức</option>
          </select>
        </div>
        <div className="t-fcell">
          <span className="t-lab">Kết quả</span>
          <p className="t-hint t-num" style={{ margin: 0, lineHeight: '26px' }}>
            {permissions.length} quyền
          </p>
        </div>
        <div className="t-fcell t-fcell-act">
          <button
            className="btn btn-sm"
            type="button"
            onClick={() => {
              setQuery('');
              setScopeFilter('all');
            }}
          >
            Xoá lọc
          </button>
        </div>
      </div>

      <div className="t-panel">
        <div className="t-panel-hd">
          <div>
            <div className="t-panel-t">Cây quyền</div>
            <div className="t-panel-x">Module → Phạm vi → Mã quyền.</div>
          </div>
        </div>
        <div className="t-panel-bd t-panel-bd-tight">
          {loading ? (
            <div className="admin-tree-empty">Đang tải danh mục quyền…</div>
          ) : permissionGroups.length === 0 ? (
            <div className="t-empty">
              <Info className="t-ic" aria-hidden="true" />
              <h2>Không có permission phù hợp bộ lọc.</h2>
              <p>Thử xoá từ khoá hoặc chọn scope khác.</p>
            </div>
          ) : (
            <div className="admin-tree" role="tree" aria-label="Cây quyền">
              {permissionGroups.map(([moduleName, scopesByModule]) => {
                const moduleCount = scopesByModule.reduce(
                  (total, [, items]) => total + items.length,
                  0
                );
                return (
                  <details className="admin-tree-module" key={moduleName} open>
                    <summary className="admin-tree-node admin-tree-module-node">
                      <span className="admin-tree-label">{moduleName}</span>
                      <span className="admin-tree-count">{moduleCount} quyền</span>
                    </summary>
                    <div className="admin-tree-children">
                      {scopesByModule.map(([scopeName, items]) => (
                        <details className="admin-tree-scope" key={scopeName} open>
                          <summary className="admin-tree-node admin-tree-scope-node">
                            <span className="t-lab t-lab-d">{identityScopeLabel(scopeName)}</span>
                            <span className="admin-tree-count">{items.length} quyền</span>
                          </summary>
                          <ul className="admin-tree-list">
                            {items.map((permission) => (
                              <li className="admin-tree-leaf" key={permission.id} role="treeitem">
                                <div className="admin-tree-leaf-copy">
                                  <code className="admin-tree-key">{permission.key}</code>
                                  {permission.description && <span>{permission.description}</span>}
                                </div>
                                <span className="admin-tree-scope-badge">
                                  {identityScopeLabel(permission.scope)}
                                </span>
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
        </div>
      </div>

      {showCreateModal && (
        <div className="modal-backdrop">
          <div
            className="modal t-modal-form"
            style={{ width: '600px', maxWidth: 'calc(100vw - 48px)' }}
            role="dialog"
            aria-modal="true"
            aria-labelledby="create-permission-title"
          >
            <h3 id="create-permission-title">Tạo quyền</h3>
            <form onSubmit={handleCreate}>
              <InputField
                label="Permission Key"
                value={key}
                onChange={(event) => setKey(event.target.value)}
                required
                placeholder="Ví dụ: identity.users.read.global"
              />
              <InputField
                label="Module"
                value={module}
                onChange={(event) => setModule(event.target.value)}
                required
                placeholder="Ví dụ: identity"
              />
              <div className="form-group">
                <label className="form-label" htmlFor="perm-scope">
                  Scope
                </label>
                <select
                  id="perm-scope"
                  className="form-select"
                  value={scope}
                  onChange={(event) => setScope(event.target.value)}
                >
                  <option value="global">Toàn hệ thống</option>
                  <option value="organization">Tổ chức</option>
                  <option value="both">Toàn hệ thống và tổ chức</option>
                </select>
              </div>
              <InputField
                label="Mô tả"
                value={description}
                onChange={(event) => setDescription(event.target.value)}
                placeholder="Mô tả quyền này cấp"
              />
              <div className="modal-actions">
                <button
                  type="button"
                  className="btn btn-secondary"
                  onClick={() => setShowCreateModal(false)}
                >
                  Hủy
                </button>
                <button type="submit" className="btn btn-primary">
                  Tạo quyền
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </section>
  );
}
