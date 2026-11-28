import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { operationError } from '../../shared/operationErrors';
import { DataState, KpiCard, KpiRow, Modal, PageHeader, Pagination, StatusBadge } from '../ui';

/** Số sự kiện cách ly mỗi trang; dùng chung cho request và cho `page`. */
const PAGE_SIZE = 25;

type Message = {
  id: string;
  eventType: string;
  aggregateType: string;
  aggregateId: string;
  attempts: number;
  quarantinedAt: string;
  quarantineReason: string | null;
  lastError: string | null;
};
type Audit = { id: string; action: string; actor: string; reason: string; at: string };
export function OutboxPage() {
  const [detailId, setDetailId] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [items, setItems] = useState<Message[]>([]);
  const [backlog, setBacklog] = useState<number | null>(null);
  const [skip, setSkip] = useState(0);
  const [busy, setBusy] = useState(false);
  const [loading, setLoading] = useState(true);
  const locked = useRef(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [selected, setSelected] = useState<{ id: string; action: 'replay' | 'dismiss' } | null>(
    null
  );
  const [reason, setReason] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const [history, setHistory] = useState<Audit[] | null>(null);
  const load = useCallback(
    async (signal?: AbortSignal) => {
      setLoading(true);
      setError('');
      setItems([]);
      try {
        const [queue, count] = await Promise.all([
          apiFetch<{ items: Message[] }>(
            `/api/v1/outbox/quarantine?take=${PAGE_SIZE}&skip=${skip}`,
            { signal }
          ),
          apiFetch<{ backlog: number }>('/api/v1/outbox/backlog', { signal }),
        ]);
        if (!signal?.aborted) {
          setItems(queue.items);
          setBacklog(count.backlog);
        }
      } catch (e) {
        if (!signal?.aborted) setError(operationError(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [skip]
  );
  useEffect(() => {
    const c = new AbortController();
    void load(c.signal);
    return () => c.abort();
  }, [load]);
  const submit = async (event: FormEvent) => {
    event.preventDefault();
    if (!selected || !confirmed || locked.current) return;
    locked.current = true;
    setBusy(true);
    setError('');
    setNotice('');
    try {
      await apiFetch(`/api/v1/outbox/quarantine/${selected.id}/${selected.action}`, {
        method: 'POST',
        body: JSON.stringify({ reason: reason.trim() }),
      });
      setNotice(
        selected.action === 'replay'
          ? 'Đã xếp lịch xử lý lại. Theo dõi đơn hàng và kết quả trước khi đóng sự cố.'
          : 'Đã ghi nhận bỏ qua sự kiện cùng lý do.'
      );
      setSelected(null);
      setHistory(null);
      await load();
    } catch (e) {
      setError(operationError(e));
    } finally {
      locked.current = false;
      setBusy(false);
    }
  };
  const showHistory = async (id: string) => {
    if (busy) return;
    setBusy(true);
    setError('');
    setHistory(null);
    try {
      setHistory(
        (await apiFetch<{ items: Audit[] }>(`/api/v1/outbox/quarantine/${id}/actions`)).items
      );
    } catch (e) {
      setError(operationError(e));
    } finally {
      setBusy(false);
    }
  };
  const page = Math.floor(skip / PAGE_SIZE) + 1;
  const hasNext = items.length >= PAGE_SIZE;
  // API không trả tổng số bản ghi: trang hiện tại là trang cuối khi số dòng
  // trả về chưa đầy một trang, nên `pageCount` chỉ cần thêm một trang dự phòng.
  const pageCount = page + (hasNext ? 1 : 0);
  const goToPage = (next: number) => {
    setSelected(null);
    setDetailId(null);
    setHistory(null);
    setSkip(Math.max(0, next - 1) * PAGE_SIZE);
  };
  return (
    <section className="t-stack text-ink">
      <PageHeader
        eyebrow="Hệ thống"
        title="Hàng chờ sự kiện"
        description="Theo dõi Outbox và xử lý sự kiện cách ly sau khi đã xác định nguyên nhân."
        actions={
          <button
            className="btn btn-secondary"
            disabled={busy || loading}
            onClick={() => void load()}
          >
            Tải lại
          </button>
        }
      />
      <KpiRow>
        <KpiCard label="Chưa hoàn tất" value={loading ? '…' : (backlog ?? '—')} />
        <KpiCard label="Mục trong trang" value={loading ? '…' : items.length} />
        <KpiCard label="Trang hiện tại" value={page} />
      </KpiRow>
      <div className="pen-toolbar">
        <label>
          Tìm trong trang
          <input
            className="form-input"
            placeholder="Tìm loại sự kiện hoặc mã"
            value={query}
            onChange={(e) => setQuery(e.target.value)}
          />
        </label>
      </div>
      {error && (
        <p className="ui-error-banner" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="ui-success-banner" role="status">
          {notice}
        </p>
      )}
      {selected && (
        <Modal
          open
          onClose={() => {
            if (!busy) setSelected(null);
          }}
          title={selected.action === 'replay' ? 'Xác nhận xử lý lại' : 'Xác nhận bỏ qua'}
          size="form"
        >
          <form className="t-panel t-panel-bd space-y-3" onSubmit={(e) => void submit(e)}>
            <h2 className="font-bold">
              {selected.action === 'replay' ? 'Xác nhận xử lý lại' : 'Xác nhận bỏ qua'} sự kiện
            </h2>
            <p className="break-all text-sm text-muted">{selected.id}</p>
            <label className="grid gap-1 text-sm">
              Lý do và căn cứ phê duyệt
              <textarea
                className="min-h-24 rounded-lg border border-border bg-base p-3"
                maxLength={1000}
                required
                value={reason}
                disabled={busy}
                onChange={(e) => setReason(e.target.value)}
              />
            </label>
            <label className="flex min-h-11 items-center gap-3 text-sm">
              <input
                type="checkbox"
                required
                checked={confirmed}
                disabled={busy}
                onChange={(e) => setConfirmed(e.target.checked)}
              />
              Tôi đã kiểm tra nguyên nhân và tác động nghiệp vụ.
            </label>
            <div className="flex gap-3">
              <button className="btn btn-primary" disabled={busy || !confirmed}>
                Xác nhận
              </button>
              <button
                type="button"
                className="btn btn-secondary"
                disabled={busy}
                onClick={() => setSelected(null)}
              >
                Hủy
              </button>
            </div>
          </form>
        </Modal>
      )}
      {loading ? (
        <DataState tone="loading" />
      ) : items.length === 0 ? (
        <div className="t-panel">
          <DataState tone="empty" title="Không có sự kiện cách ly ở trang này" />
        </div>
      ) : (
        <>
          <section className="t-panel">
            <div className="t-panel-hd">
              <div>
                <h2 className="t-panel-t">Sự kiện cách ly</h2>
                <p className="t-panel-x">Kiểm tra nguyên nhân trước khi xử lý lại</p>
              </div>
            </div>
            <table className="t-tbl pen-responsive-table">
              <thead>
                <tr>
                  <th>Loại sự kiện · mã</th>
                  <th>Lần thử</th>
                  <th>Tình trạng</th>
                  <th>Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {items
                  .filter((item) =>
                    `${item.eventType} ${item.id} ${item.aggregateId}`
                      .toLowerCase()
                      .includes(query.toLowerCase())
                  )
                  .map((item) => (
                    <tr key={item.id}>
                      <td data-label="Loại sự kiện">
                        <strong>{item.eventType}</strong>
                        <div className="t-cell-sub">
                          {item.id.slice(0, 8)} · {item.aggregateType}
                        </div>
                      </td>
                      <td data-label="Lần thử">{item.attempts} lần thử</td>
                      <td data-label="Tình trạng">
                        <StatusBadge tone="danger">
                          {(item.quarantineReason ?? item.lastError ?? '').includes('Brevo')
                            ? 'Lỗi gửi email'
                            : 'Đang cách ly'}
                        </StatusBadge>
                      </td>
                      <td data-label="Thao tác">
                        <button
                          className="pen-detail-link"
                          onClick={() => {
                            setDetailId(item.id);
                            setHistory(null);
                          }}
                        >
                          Chi tiết →
                        </button>
                      </td>
                    </tr>
                  ))}
              </tbody>
            </table>
          </section>
          {items
            .filter((item) => item.id === detailId)
            .map((item) => (
              <section
                className="pen-detail t-stack"
                key={item.id}
                aria-label="Chi tiết sự kiện cách ly"
              >
                <div className="pen-actions">
                  <h2 className="t-panel-t">{item.eventType}</h2>
                  <button
                    className="btn btn-secondary"
                    onClick={() => {
                      setDetailId(null);
                      setHistory(null);
                    }}
                  >
                    Đóng chi tiết
                  </button>
                </div>
                <dl>
                  <div>
                    <dt>Mã sự kiện</dt>
                    <dd>{item.id}</dd>
                  </div>
                  <div>
                    <dt>Đối tượng</dt>
                    <dd>
                      {item.aggregateType} · {item.aggregateId}
                    </dd>
                  </div>
                  <div>
                    <dt>Cách ly lúc</dt>
                    <dd>{new Date(item.quarantinedAt).toLocaleString('vi-VN')}</dd>
                  </div>
                  <div>
                    <dt>Số lần thử</dt>
                    <dd>{item.attempts}</dd>
                  </div>
                </dl>
                <p className="break-words text-sm text-muted">
                  {item.quarantineReason ?? item.lastError ?? 'Chưa có lý do'}
                </p>
                <div className="pen-actions">
                  {(['replay', 'dismiss'] as const).map((action) => (
                    <button
                      className="btn btn-secondary"
                      disabled={busy}
                      key={action}
                      onClick={() => {
                        setSelected({ id: item.id, action });
                        setReason('');
                        setConfirmed(false);
                        setHistory(null);
                      }}
                    >
                      {action === 'replay' ? 'Xử lý lại' : 'Bỏ qua có lý do'}
                    </button>
                  ))}
                  <button
                    className="btn btn-secondary"
                    disabled={busy}
                    onClick={() => void showHistory(item.id)}
                  >
                    Lịch sử xử lý
                  </button>
                </div>
              </section>
            ))}
        </>
      )}
      {history && (
        <section className="t-panel t-panel-bd space-y-2" aria-label="Lịch sử xử lý">
          <h2 className="font-bold">Lịch sử xử lý</h2>
          {history.length === 0 ? (
            <p>Chưa có thao tác.</p>
          ) : (
            history.map((a) => (
              <p className="break-words text-sm" key={a.id}>
                {new Date(a.at).toLocaleString('vi-VN')} · {a.action} · {a.actor} · {a.reason}
              </p>
            ))
          )}
        </section>
      )}
      {!loading && (
        <Pagination
          page={page}
          pageCount={pageCount}
          onChange={goToPage}
          summary={`${items.length} sự kiện cách ly · Trang ${page}`}
        />
      )}
    </section>
  );
}
