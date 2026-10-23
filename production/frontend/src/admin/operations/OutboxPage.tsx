import { type FormEvent, useCallback, useEffect, useRef, useState } from 'react';
import { apiFetch } from '../../shared/apiClient.v2';
import { operationError } from '../../shared/operationErrors';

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
const button =
  'min-h-11 rounded-lg border border-border px-4 py-2 text-sm font-semibold text-ink hover:border-accent disabled:opacity-50';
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
          apiFetch<{ items: Message[] }>(`/api/v1/outbox/quarantine?take=25&skip=${skip}`, {
            signal,
          }),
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
  return (
    <section className="space-y-5 text-ink">
      <header className="flex flex-wrap justify-between gap-3">
        <div>
          <h1 className="text-2xl font-bold">Hàng chờ sự kiện</h1>
          <p className="mt-2 text-sm text-muted">
            Theo dõi Outbox và xử lý sự kiện cách ly sau khi đã xác định nguyên nhân.
          </p>
        </div>
        <button className={button} disabled={busy || loading} onClick={() => void load()}>
          Tải lại
        </button>
      </header>
      <p className="rounded-xl border border-border bg-surface p-4">
        Sự kiện chưa hoàn tất: <strong>{backlog ?? '—'}</strong>
      </p>
      {error && (
        <p className="ui-error-banner" role="alert">
          {error}
        </p>
      )}
      {notice && <p role="status">{notice}</p>}
      {selected && (
        <form
          className="space-y-3 rounded-xl border border-accent/40 bg-surface p-4"
          onSubmit={(e) => void submit(e)}
        >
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
            <button className={button} disabled={busy || !confirmed}>
              Xác nhận
            </button>
            <button
              type="button"
              className={button}
              disabled={busy}
              onClick={() => setSelected(null)}
            >
              Hủy
            </button>
          </div>
        </form>
      )}
      {loading ? (
        <p role="status">Đang tải…</p>
      ) : items.length === 0 ? (
        <p>Không có sự kiện cách ly ở trang này.</p>
      ) : (
        items.map((item) => (
          <article
            className="space-y-3 rounded-xl border border-border bg-surface p-4"
            key={item.id}
          >
            <h2 className="font-bold">{item.eventType}</h2>
            <p className="break-all text-sm text-muted">
              {item.aggregateType} · {item.aggregateId} · {item.id}
            </p>
            <p className="text-sm">
              {item.attempts} lần thử · Cách ly{' '}
              {new Date(item.quarantinedAt).toLocaleString('vi-VN')}
            </p>
            <p className="break-words text-sm text-muted">
              {item.quarantineReason ?? item.lastError ?? 'Chưa có lý do'}
            </p>
            <div className="flex flex-wrap gap-3">
              {(['replay', 'dismiss'] as const).map((action) => (
                <button
                  className={button}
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
              <button className={button} disabled={busy} onClick={() => void showHistory(item.id)}>
                Lịch sử xử lý
              </button>
            </div>
          </article>
        ))
      )}
      {history && (
        <section
          className="space-y-2 rounded-xl border border-border p-4"
          aria-label="Lịch sử xử lý"
        >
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
      <nav className="flex gap-3" aria-label="Phân trang hàng chờ">
        <button
          className={button}
          disabled={skip === 0 || busy || loading}
          onClick={() => {
            setSelected(null);
            setHistory(null);
            setSkip(skip - 25);
          }}
        >
          Trang trước
        </button>
        <button
          className={button}
          disabled={items.length < 25 || busy || loading}
          onClick={() => {
            setSelected(null);
            setHistory(null);
            setSkip(skip + 25);
          }}
        >
          Trang sau
        </button>
      </nav>
    </section>
  );
}
