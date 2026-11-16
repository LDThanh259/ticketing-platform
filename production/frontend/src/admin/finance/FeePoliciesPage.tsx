import { useCallback, useEffect, useMemo, useState } from 'react';
import { ApiError } from '../../shared/apiTypes';
import { apiFetch } from '../../shared/apiClient.v2';

const API = '/api/admin/fee-policies';
const REFUND_REASONS = ['OrganizerCancelled', 'SystemError', 'BuyerRequested'] as const;

type RefundReason = (typeof REFUND_REASONS)[number];
type FeePolicyStatus = 0 | 1 | 2;
type FeePolicy = {
  id: string;
  version: number;
  status: FeePolicyStatus;
  effectiveFrom: string;
  effectiveTo: string | null;
  feeType: 'Percentage' | 'FixedPerOrder' | 'Combined' | null;
  percentageRate: number | null;
  fixedPerOrderMinor: number | null;
  minimumFeeMinor: number | null;
  maximumFeeMinor: number | null;
  vatEnabled: boolean | null;
  vatRate: number | null;
  roundingMode: 'HalfUp' | 'ToEven';
  supportedCurrencies: string[];
  feeBearer: 'Buyer' | 'Organizer' | null;
  refundFeeRules: Partial<Record<RefundReason, boolean>>;
  createdBy: string | null;
  createdAt: string;
  publishedBy: string | null;
  publishedAt: string | null;
  changeNote: string | null;
};

type Draft = {
  effectiveFrom: string;
  feeType: string;
  percentageRate: string;
  fixedPerOrderMinor: string;
  minimumFeeMinor: string;
  maximumFeeMinor: string;
  vatEnabled: boolean | null;
  vatRate: string;
  roundingMode: 'HalfUp' | 'ToEven';
  supportedCurrencies: string;
  feeBearer: 'Organizer';
  refundFeeRules: Partial<Record<RefundReason, boolean>>;
  changeNote: string;
};

type ValidationResult = { valid: boolean; errors: string[] };

const blankDraft = (): Draft => ({
  effectiveFrom: new Date().toISOString().slice(0, 16),
  feeType: '',
  percentageRate: '',
  fixedPerOrderMinor: '',
  minimumFeeMinor: '',
  maximumFeeMinor: '',
  vatEnabled: null,
  vatRate: '',
  roundingMode: 'HalfUp',
  supportedCurrencies: '',
  feeBearer: 'Organizer',
  refundFeeRules: {},
  changeNote: '',
});

const fieldClass = 'mt-1 min-h-11 w-full rounded-lg border border-border bg-base px-3 py-2 text-sm text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent';
const labelClass = 'block text-sm font-semibold text-ink';

export function FeePoliciesPage() {
  const [policies, setPolicies] = useState<FeePolicy[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [draft, setDraft] = useState<Draft>(blankDraft);
  const [dirty, setDirty] = useState(false);
  const [editing, setEditing] = useState(false);
  const [validation, setValidation] = useState<ValidationResult | null>(null);
  const [compareId, setCompareId] = useState('');
  const [comparison, setComparison] = useState<Record<string, { before: unknown; after: unknown }> | null>(null);

  const selected = useMemo(() => policies.find((policy) => policy.id === selectedId) ?? null, [policies, selectedId]);

  const load = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      const rows = await apiFetch<FeePolicy[]>(API);
      setPolicies(rows);
      setSelectedId((current) => current && rows.some((row) => row.id === current) ? current : rows[0]?.id ?? null);
    } catch (cause) {
      setError(messageOf(cause, 'Không tải được lịch sử FeePolicy.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  useEffect(() => {
    if (!selected) return;
    setDraft(toDraft(selected));
    setDirty(false);
    setEditing(selected.status === 0);
    setValidation(null);
    setComparison(null);
  }, [selected]);

  const update = <K extends keyof Draft>(key: K, value: Draft[K]) => {
    setDraft((current) => ({ ...current, [key]: value }));
    setDirty(true);
    setValidation(null);
  };

  const startNew = () => {
    setSelectedId(null);
    setDraft(blankDraft());
    setDirty(true);
    setEditing(true);
    setValidation(null);
    setComparison(null);
    setError('');
  };

  const requestBody = () => ({
    effectiveFrom: new Date(`${draft.effectiveFrom}:00Z`).toISOString(),
    feeType: draft.feeType || null,
    percentageRate: numberOrNull(draft.percentageRate),
    fixedPerOrderMinor: integerOrNull(draft.fixedPerOrderMinor),
    minimumFeeMinor: integerOrNull(draft.minimumFeeMinor),
    maximumFeeMinor: integerOrNull(draft.maximumFeeMinor),
    vatEnabled: draft.vatEnabled,
    vatRate: numberOrNull(draft.vatRate),
    roundingMode: draft.roundingMode,
    supportedCurrencies: draft.supportedCurrencies.split(',').map((code) => code.trim()).filter(Boolean),
    feeBearer: draft.feeBearer,
    refundFeeRules: draft.refundFeeRules,
    changeNote: draft.changeNote.trim() || null,
  });

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    setSaving(true);
    setError('');
    try {
      const body = requestBody();
      const saved = selectedId
        ? await apiFetch<FeePolicy>(`${API}/${selectedId}`, { method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })
        : await apiFetch<FeePolicy>(API, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
      setSelectedId(saved.id);
      setDirty(false);
      setEditing(true);
      await load();
    } catch (cause) {
      setError(messageOf(cause, 'Không lưu được bản nháp.'));
    } finally {
      setSaving(false);
    }
  };

  const validate = async () => {
    if (dirty) {
      setError('Hãy lưu thay đổi trước khi kiểm tra policy.');
      return;
    }
    if (!selectedId) {
      setError('Hãy lưu bản nháp trước khi kiểm tra.');
      return;
    }
    setError('');
    try {
      const result = await apiFetch<ValidationResult>(`${API}/${selectedId}/validate`, { method: 'POST' });
      setValidation(result);
    } catch (cause) {
      setError(messageOf(cause, 'Không kiểm tra được FeePolicy.'));
    }
  };

  const publish = async () => {
    if (!selectedId || dirty || !validation?.valid) return;
    setSaving(true);
    setError('');
    try {
      await apiFetch<FeePolicy>(`${API}/${selectedId}/publish`, { method: 'POST' });
      setEditing(false);
      await load();
    } catch (cause) {
      setError(messageOf(cause, 'Không publish được FeePolicy.'));
    } finally {
      setSaving(false);
    }
  };

  const compare = async () => {
    if (!selectedId || !compareId) return;
    setError('');
    try {
      const result = await apiFetch<{ changedFields: Record<string, { before: unknown; after: unknown }> }>(`${API}/${selectedId}/compare/${compareId}`);
      setComparison(result.changedFields);
    } catch (cause) {
      setError(messageOf(cause, 'Không so sánh được phiên bản.'));
    }
  };

  return (
    <section className="space-y-5" aria-labelledby="fee-policies-heading">
      <header className="flex flex-wrap items-end justify-between gap-3">
        <div>
          <p className="text-xs font-bold uppercase tracking-[0.18em] text-accent">Tài chính · toàn hệ thống</p>
          <h1 id="fee-policies-heading" className="mt-1 text-2xl font-bold text-ink">Chính sách phí</h1>
          <p className="mt-1 max-w-3xl text-sm text-muted">Phiên bản đã publish không thể sửa. Chỉ policy đang hỗ trợ currency mới được dùng cho checkout.</p>
        </div>
        <button type="button" className="btn btn-primary min-h-11" onClick={startNew}>Tạo bản nháp</button>
      </header>

      {error && <div className="ui-error-banner" role="alert">{error}</div>}

      <div className="grid gap-5 xl:grid-cols-[minmax(18rem,0.8fr)_minmax(0,1.2fr)]">
        <section className="rounded-xl border border-border bg-surface p-4" aria-labelledby="fee-history-heading">
          <h2 id="fee-history-heading" className="text-sm font-bold text-ink">Lịch sử phiên bản</h2>
          {loading ? <p role="status" className="mt-4 text-sm text-muted">Đang tải FeePolicy…</p> : policies.length === 0 ? (
            <div className="mt-4 rounded-lg border border-dashed border-border p-4 text-sm text-muted">Chưa có phiên bản FeePolicy.</div>
          ) : (
            <ul className="mt-3 space-y-2">
              {policies.map((policy) => (
                <li key={policy.id}>
                  <button type="button" onClick={() => setSelectedId(policy.id)} aria-pressed={selectedId === policy.id}
                    className={`w-full rounded-lg border p-3 text-left transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-accent ${selectedId === policy.id ? 'border-accent bg-accent/10' : 'border-border bg-base hover:border-accent/60'}`}>
                    <span className="flex items-center justify-between gap-2">
                      <strong className="text-sm text-ink">v{policy.version}{policy.version === 0 ? ' · legacy-zero' : ''}</strong>
                      <span className="rounded-full border border-border px-2 py-0.5 text-xs text-muted">{statusLabel(policy.status)}</span>
                    </span>
                    <span className="mt-1 block text-xs text-muted">Hiệu lực {formatDate(policy.effectiveFrom)} · {policy.supportedCurrencies.join(', ') || 'chưa chọn currency'}</span>
                    {policy.changeNote && <span className="mt-1 block truncate text-xs text-muted">{policy.changeNote}</span>}
                  </button>
                </li>
              ))}
            </ul>
          )}
        </section>

        <section className="rounded-xl border border-border bg-surface p-4" aria-labelledby="fee-editor-heading">
          <div className="flex flex-wrap items-start justify-between gap-3">
            <div>
              <h2 id="fee-editor-heading" className="text-sm font-bold text-ink">{selected ? `FeePolicy v${selected.version}` : 'Bản nháp mới'}</h2>
              <p className="mt-1 text-xs text-muted">Phạm vi: toàn hệ thống · FeeBearer hiện chỉ hỗ trợ Organizer.</p>
            </div>
            {selected && policies.length > 1 && <div className="flex items-center gap-2">
              <label htmlFor="fee-compare" className="sr-only">So sánh với phiên bản</label>
              <select id="fee-compare" className="min-h-10 rounded-lg border border-border bg-base px-2 text-sm text-ink" value={compareId} onChange={(event) => setCompareId(event.target.value)}>
                <option value="">So sánh với…</option>
                {policies.filter((policy) => policy.id !== selected.id).map((policy) => <option key={policy.id} value={policy.id}>v{policy.version}</option>)}
              </select>
              <button type="button" className="btn btn-secondary min-h-10" disabled={!compareId} onClick={() => void compare()}>So sánh</button>
            </div>}
          </div>

          {selected && !editing ? <PolicyDetails policy={selected} /> : (
            <form className="mt-4 space-y-4" onSubmit={(event) => void save(event)}>
              <fieldset disabled={!editing || saving} className="space-y-4">
                <legend className="sr-only">Thông số bản nháp</legend>
                <div className="grid gap-3 sm:grid-cols-2">
                  <label className={labelClass}>Hiệu lực từ (UTC)<input className={fieldClass} type="datetime-local" value={draft.effectiveFrom} onChange={(event) => update('effectiveFrom', event.target.value)} required /></label>
                  <label className={labelClass}>Loại phí<select className={fieldClass} value={draft.feeType} onChange={(event) => update('feeType', event.target.value)}><option value="">Chọn loại phí</option><option value="Percentage">Tỷ lệ phần trăm</option><option value="FixedPerOrder">Cố định theo đơn</option><option value="Combined">Kết hợp</option></select></label>
                  {(draft.feeType === 'Percentage' || draft.feeType === 'Combined') && <label className={labelClass}>Tỷ lệ (%)<input className={fieldClass} type="number" min="0" max="100" step="any" value={draft.percentageRate} onChange={(event) => update('percentageRate', event.target.value)} /></label>}
                  {(draft.feeType === 'FixedPerOrder' || draft.feeType === 'Combined') && <label className={labelClass}>Phí cố định (minor units)<input className={fieldClass} type="number" min="0" step="1" value={draft.fixedPerOrderMinor} onChange={(event) => update('fixedPerOrderMinor', event.target.value)} /></label>}
                  <label className={labelClass}>Phí tối thiểu (minor units)<input className={fieldClass} type="number" min="0" step="1" value={draft.minimumFeeMinor} onChange={(event) => update('minimumFeeMinor', event.target.value)} /></label>
                  <label className={labelClass}>Phí tối đa (minor units)<input className={fieldClass} type="number" min="0" step="1" value={draft.maximumFeeMinor} onChange={(event) => update('maximumFeeMinor', event.target.value)} /></label>
                  <label className={labelClass}>Currency áp dụng<input className={fieldClass} value={draft.supportedCurrencies} onChange={(event) => update('supportedCurrencies', event.target.value)} placeholder="Nhập mã currency, phân tách bằng dấu phẩy" aria-describedby="fee-currency-hint" /></label>
                  <label className={labelClass}>Làm tròn<select className={fieldClass} value={draft.roundingMode} onChange={(event) => update('roundingMode', event.target.value as Draft['roundingMode'])}><option value="HalfUp">Half-up</option><option value="ToEven">Half-even</option></select></label>
                </div>
                <p id="fee-currency-hint" className="-mt-2 text-xs text-muted">Danh sách này phải khớp với currency của policy; không có policy phù hợp thì checkout sẽ bị chặn.</p>

                <fieldset className="rounded-lg border border-border p-3">
                  <legend className="px-1 text-sm font-semibold text-ink">VAT trên phí</legend>
                  <div className="flex flex-wrap gap-4">
                    <label className="flex min-h-11 items-center gap-2 text-sm text-ink"><input type="radio" name="vat-enabled" checked={draft.vatEnabled === true} onChange={() => update('vatEnabled', true)} />Bật</label>
                    <label className="flex min-h-11 items-center gap-2 text-sm text-ink"><input type="radio" name="vat-enabled" checked={draft.vatEnabled === false} onChange={() => update('vatEnabled', false)} />Tắt</label>
                  </div>
                  {draft.vatEnabled === true && <label className={`${labelClass} mt-3 max-w-xs`}>Tỷ lệ VAT (%)<input className={fieldClass} type="number" min="0" max="100" step="any" value={draft.vatRate} onChange={(event) => update('vatRate', event.target.value)} /></label>}
                </fieldset>

                <fieldset className="rounded-lg border border-border p-3">
                  <legend className="px-1 text-sm font-semibold text-ink">Hoàn phí nền tảng</legend>
                  <div className="space-y-3">
                    {REFUND_REASONS.map((reason) => <fieldset key={reason} className="flex flex-wrap items-center gap-x-4 gap-y-1 text-sm">
                      <legend className="w-full font-medium text-ink">{refundReasonLabel(reason)}</legend>
                      <label className="flex min-h-11 items-center gap-2 text-muted"><input type="radio" name={`refund-${reason}`} checked={draft.refundFeeRules[reason] === true} onChange={() => update('refundFeeRules', { ...draft.refundFeeRules, [reason]: true })} />Hoàn phí</label>
                      <label className="flex min-h-11 items-center gap-2 text-muted"><input type="radio" name={`refund-${reason}`} checked={draft.refundFeeRules[reason] === false} onChange={() => update('refundFeeRules', { ...draft.refundFeeRules, [reason]: false })} />Giữ phí</label>
                    </fieldset>)}
                  </div>
                  <p className="mt-1 text-xs text-muted">Chọn rõ từng lý do; policy chưa đủ quy tắc sẽ không được publish.</p>
                </fieldset>
                <label className={labelClass}>Ghi chú thay đổi<textarea className={`${fieldClass} min-h-20`} maxLength={1000} value={draft.changeNote} onChange={(event) => update('changeNote', event.target.value)} /></label>
              </fieldset>

              {validation && <div className={validation.valid ? 'rounded-lg border border-emerald-500/30 bg-emerald-500/10 p-3 text-sm text-emerald-200' : 'ui-error-banner'} role={validation.valid ? 'status' : 'alert'}>
                {validation.valid ? 'Policy hợp lệ để publish.' : <ul className="list-disc space-y-1 pl-5">{validation.errors.map((item) => <li key={item}>{item}</li>)}</ul>}
              </div>}
              <div className="flex flex-wrap gap-2">
                <button type="submit" className="btn btn-primary min-h-11" disabled={!editing || saving}>{saving ? 'Đang lưu…' : 'Lưu bản nháp'}</button>
                <button type="button" className="btn btn-secondary min-h-11" disabled={!selectedId || dirty || saving || !editing} onClick={() => void validate()}>Kiểm tra policy</button>
                <button type="button" className="btn btn-secondary min-h-11" disabled={!validation?.valid || dirty || saving || !selectedId || !editing} onClick={() => void publish()}>Publish policy</button>
              </div>
            </form>
          )}

          {comparison && <div className="mt-4 rounded-lg border border-border bg-base p-3">
            <h3 className="text-sm font-bold text-ink">Các trường khác nhau</h3>
            {Object.keys(comparison).length === 0 ? <p className="mt-2 text-sm text-muted">Hai phiên bản giống nhau.</p> : <ul className="mt-2 space-y-2 text-xs">
              {Object.entries(comparison).map(([key, value]) => <li key={key} className="grid gap-1 sm:grid-cols-[12rem_1fr]"><strong className="text-ink">{key}</strong><span className="break-all text-muted">{JSON.stringify(value.before)} → {JSON.stringify(value.after)}</span></li>)}
            </ul>}
          </div>}
        </section>
      </div>
    </section>
  );
}

function PolicyDetails({ policy }: { policy: FeePolicy }) {
  return <dl className="mt-4 grid gap-3 rounded-lg border border-border bg-base p-4 text-sm sm:grid-cols-2">
    <Detail label="Trạng thái" value={statusLabel(policy.status)} />
    <Detail label="Hiệu lực từ (UTC)" value={formatDate(policy.effectiveFrom)} />
    <Detail label="Loại phí" value={policy.feeType ?? 'Chưa cấu hình'} />
    <Detail label="Currency" value={policy.supportedCurrencies.join(', ') || 'Chưa cấu hình'} />
    <Detail label="Tỷ lệ" value={policy.percentageRate === null ? 'Chưa cấu hình' : `${policy.percentageRate}%`} />
    <Detail label="Phí cố định" value={policy.fixedPerOrderMinor === null ? 'Chưa cấu hình' : String(policy.fixedPerOrderMinor)} />
    <Detail label="Min / max" value={`${policy.minimumFeeMinor ?? '—'} / ${policy.maximumFeeMinor ?? '—'}`} />
    <Detail label="VAT" value={policy.vatEnabled === null ? 'Chưa cấu hình' : policy.vatEnabled ? `${policy.vatRate ?? 'Chưa có tỷ lệ'}%` : 'Tắt'} />
    <Detail label="FeeBearer" value={policy.feeBearer ?? 'Chưa cấu hình'} />
    <Detail label="Hoàn platform fee" value={REFUND_REASONS.some((reason) => typeof policy.refundFeeRules[reason] !== 'boolean') ? 'Chưa cấu hình đầy đủ' : REFUND_REASONS.filter((reason) => policy.refundFeeRules[reason]).map(refundReasonLabel).join(', ') || 'Không hoàn'} />
    <Detail label="Người tạo" value={policy.createdBy ?? 'Không có dữ liệu'} />
    <Detail label="Người publish" value={policy.publishedBy ?? 'Chưa publish'} />
    <Detail label="Ghi chú" value={policy.changeNote ?? '—'} />
  </dl>;
}

function Detail({ label, value }: { label: string; value: string }) {
  return <div><dt className="text-xs text-muted">{label}</dt><dd className="mt-1 break-words font-medium text-ink">{value}</dd></div>;
}

function statusLabel(status: FeePolicyStatus): string {
  return ['Draft', 'Active', 'Retired'][status] ?? 'Không xác định';
}

function toDraft(policy: FeePolicy): Draft {
  return {
    effectiveFrom: policy.effectiveFrom.slice(0, 16),
    feeType: policy.feeType ?? '',
    percentageRate: policy.percentageRate?.toString() ?? '',
    fixedPerOrderMinor: policy.fixedPerOrderMinor?.toString() ?? '',
    minimumFeeMinor: policy.minimumFeeMinor?.toString() ?? '',
    maximumFeeMinor: policy.maximumFeeMinor?.toString() ?? '',
    vatEnabled: policy.vatEnabled,
    vatRate: policy.vatRate?.toString() ?? '',
    roundingMode: policy.roundingMode,
    supportedCurrencies: policy.supportedCurrencies.join(', '),
    feeBearer: 'Organizer',
    refundFeeRules: { ...policy.refundFeeRules },
    changeNote: policy.changeNote ?? '',
  };
}

function numberOrNull(value: string): number | null { return value.trim() === '' ? null : Number(value); }
function integerOrNull(value: string): number | null { return value.trim() === '' ? null : Number(value); }
function formatDate(value: string): string { return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short', timeZone: 'UTC' }).format(new Date(value)); }
function refundReasonLabel(reason: RefundReason): string {
  return { OrganizerCancelled: 'Ban tổ chức hủy', SystemError: 'Lỗi hệ thống', BuyerRequested: 'Người mua yêu cầu' }[reason];
}
function messageOf(error: unknown, fallback: string): string {
  if (error instanceof ApiError) return error.message;
  return error instanceof Error ? error.message : fallback;
}
