import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { operationError } from '../../shared/operationErrors';
import { DataState, Modal, PageHeader, Pagination } from '../ui';
import { AdminButton, AdminCheckbox, AdminTextArea } from '../ui/arc';
import { DataTable, type DataTableColumn } from '../../components/dataDisplay/DataTable';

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
    if (!selected || !confirmed || !reason.trim() || locked.current) return;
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
    setHistory(null);
    setSkip(Math.max(0, next - 1) * PAGE_SIZE);
  };
  const columns: DataTableColumn<Message>[] = [
    {
      key: 'event',
      header: 'Loại sự kiện',
      render: (item) => (
        <>
          <strong>{item.eventType}</strong>
          <small className="block text-muted">
            {item.quarantineReason ?? item.lastError ?? 'Chưa có lý do'}
          </small>
        </>
      ),
    },
    {
      key: 'aggregate',
      header: 'Đối tượng',
      render: (item) => (
        <>
          <span>{item.aggregateType}</span>
          <small className="block text-muted">{item.aggregateId}</small>
        </>
      ),
    },
    { key: 'attempts', header: 'Số lần thử', render: (item) => item.attempts },
    {
      key: 'time',
      header: 'Cách ly lúc',
      render: (item) => new Date(item.quarantinedAt).toLocaleString('vi-VN'),
    },
    {
      key: 'actions',
      header: 'Thao tác',
      render: (item) => (
        <div className="flex flex-wrap gap-2">
          {(['replay', 'dismiss'] as const).map((action) => (
            <AdminButton
              variant="secondary"
              size="sm"
              type="button"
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
            </AdminButton>
          ))}
          <AdminButton
            variant="secondary"
            size="sm"
            type="button"
            disabled={busy}
            onClick={() => void showHistory(item.id)}
          >
            Lịch sử xử lý
          </AdminButton>
        </div>
      ),
    },
  ];
  return (
    <section className="t-stack text-ink">
      <PageHeader
        eyebrow="Hệ thống"
        title="Hàng chờ sự kiện"
        description="Theo dõi Outbox và xử lý sự kiện cách ly sau khi đã xác định nguyên nhân."
        actions={
          <AdminButton
            variant="secondary"
            type="button"
            loading={loading}
            disabled={busy}
            onClick={() => void load()}
          >
            Tải lại
          </AdminButton>
        }
      />
      <div className="t-panel t-panel-bd">
        <p className="t-muted">
          Sự kiện chưa hoàn tất: <strong>{backlog ?? '—'}</strong>
        </p>
      </div>
      {error && !selected && (
        <p className="ui-error-banner" role="alert">
          {error}
        </p>
      )}
      {notice && (
        <p className="ui-success-banner" role="status">
          {notice}
        </p>
      )}
      <Modal
        open={selected !== null}
        onClose={() => {
          if (!busy) setSelected(null);
        }}
        title={`${selected?.action === 'replay' ? 'Xác nhận xử lý lại' : 'Xác nhận bỏ qua'} sự kiện`}
        initialFocus="#outbox-cancel"
        description="Kiểm tra nguyên nhân và tác động nghiệp vụ trước khi xác nhận."
        footer={
          <>
            <AdminButton
              id="outbox-cancel"
              variant="secondary"
              type="button"
              disabled={busy}
              onClick={() => setSelected(null)}
            >
              Hủy
            </AdminButton>
            <AdminButton
              variant="primary"
              form="outbox-action"
              type="submit"
              loading={busy}
              disabled={busy || !confirmed || !reason.trim()}
            >
              {busy ? 'Đang xử lý…' : 'Xác nhận'}
            </AdminButton>
          </>
        }
      >
        <form id="outbox-action" className="space-y-4" onSubmit={(e) => void submit(e)}>
          {error && (
            <p className="ui-error-banner" role="alert">
              {error}
            </p>
          )}
          <p className="break-all text-sm text-muted">{selected?.id}</p>
          <AdminTextArea
            id="outbox-reason"
            label="Lý do và căn cứ phê duyệt"
            rows={4}
            maxLength={1000}
            value={reason}
            disabled={busy}
            onChange={(e) => setReason(e.target.value)}
          />
          <AdminCheckbox
            id="outbox-confirmed"
            label="Tôi đã kiểm tra nguyên nhân và tác động nghiệp vụ."
            checked={confirmed}
            disabled={busy}
            onCheckedChange={(checked) => setConfirmed(checked === true)}
          />
        </form>
      </Modal>
      {error && items.length === 0 ? (
        <DataState
          tone="error"
          title="Không tải được hàng chờ"
          description={error}
          action={
            <AdminButton variant="secondary" type="button" onClick={() => void load()}>
              Thử lại
            </AdminButton>
          }
        />
      ) : (
        <DataTable
          title="Sự kiện cách ly"
          columns={columns}
          rows={items}
          rowKey={(item) => item.id}
          loading={loading}
          loadingText="Đang tải hàng chờ…"
          emptyMessage="Không có sự kiện cách ly ở trang này."
        />
      )}
      <Modal open={history !== null} onClose={() => setHistory(null)} title="Lịch sử xử lý">
        <div className="space-y-3">
          {history === null ? null : history.length === 0 ? (
            <p>Chưa có thao tác.</p>
          ) : (
            history.map((a) => (
              <p className="break-words text-sm" key={a.id}>
                {new Date(a.at).toLocaleString('vi-VN')} · {a.action} · {a.actor} · {a.reason}
              </p>
            ))
          )}
        </div>
      </Modal>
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
