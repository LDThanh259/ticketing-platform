import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { ArrowUpRight, Download, RefreshCw, Search } from 'lucide-react';
import { AppLink } from '../../components/common/AppLink';
import {
  getImportDashboard,
  type ImportDashboard,
  type ImportEvent,
  type InventoryRow,
} from '../../shared/ticketboxImportsApi';
import { eventStatusLabel, formatDateTime } from '../catalogLabels';
import { DataState, KpiCard, KpiRow, Modal, PageHeader, Pagination, StatusBadge } from '../ui';
import './ticketbox-imports.css';

const sourceLabels = {
  partial: 'Đang nhập',
  unverified: 'Chưa xác minh',
  complete: 'Đã nhập',
};
const issues: Record<string, string> = {
  no_active_show: 'Không có suất sắp diễn hoặc đang diễn',
  no_active_ticket: 'Không có hạng vé đang hoạt động',
  invalid_map: 'Thiếu hoặc sai sơ đồ',
  invalid_section_or_mode: 'Sai khu hoặc cách bán vé',
  invalid_capacity: 'Sức chứa không hợp lệ',
  missing_bucket: 'Thiếu quỹ vé',
  bucket_capacity: 'Sức chứa quỹ vé không khớp',
  bucket_counters: 'Số vé đã bán hoặc đang giữ không hợp lệ',
  unexpected_bucket: 'Có quỹ vé cho khu ghế đánh số',
  unexpected_seats: 'Có ghế đánh số cho khu tự do',
  seat_allocation: 'Phân bổ ghế không khớp',
  seat_inventory: 'Tồn kho ghế không khớp',
};

function rowsFor(event: ImportEvent, dashboard: ImportDashboard) {
  return (
    dashboard.inventory?.filter(
      (row) => row.eventId === event.eventId && row.sourceId === event.sourceId
    ) ?? []
  );
}

function InventoryStatus({ event, rows }: { event: ImportEvent; rows: InventoryRow[] }) {
  if (event.eventStatus !== 2) return <span className="ti-muted">Chưa đối soát</span>;
  if (!rows.length) return <StatusBadge tone="warning">Thiếu dữ liệu</StatusBadge>;
  const count = rows.filter((row) => row.issues.length > 0).length;
  return count ? (
    <StatusBadge tone="danger">{count} dòng lỗi</StatusBadge>
  ) : (
    <StatusBadge tone="success">Khớp tồn kho</StatusBadge>
  );
}

function downloadReport(event: ImportEvent, rows: InventoryRow[], checkedAt: string) {
  const blob = new Blob([JSON.stringify({ event, rows, checkedAt }, null, 2)], {
    type: 'application/json',
  });
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = 'ticketbox-' + event.eventId + '.json';
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

function Detail({
  event,
  data,
  close,
}: {
  event: ImportEvent;
  data: ImportDashboard;
  close: () => void;
}) {
  const rows = rowsFor(event, data);
  const sorted = [...rows].sort(
    (a, b) =>
      Number(!!b.issues.length) - Number(!!a.issues.length) ||
      (a.showStartAt ?? '').localeCompare(b.showStartAt ?? '')
  );
  return (
    <Modal
      open
      onClose={close}
      size="xl"
      title={event.title}
      description={'Ticketbox #' + event.sourceId + ' · ' + eventStatusLabel(event.eventStatus)}
      footer={
        <>
          <button
            type="button"
            className="btn btn-secondary"
            onClick={() => downloadReport(event, rows, data.checkedAt)}
          >
            <Download size={16} aria-hidden="true" />
            Tải báo cáo JSON
          </button>
          <AppLink
            className="btn btn-primary"
            to={'/admin/event-review?eventId=' + encodeURIComponent(event.eventId)}
          >
            Mở sự kiện <ArrowUpRight size={16} aria-hidden="true" />
          </AppLink>
        </>
      }
    >
      <div className="ti-detail">
        <dl>
          <div>
            <dt>Đợt nhập</dt>
            <dd>{event.datasetId}</dd>
          </div>
          <div>
            <dt>Thời điểm nhập</dt>
            <dd>{formatDateTime(event.importedAt)}</dd>
          </div>
          <div>
            <dt>Tiến độ</dt>
            <dd>{sourceLabels[event.sourceStatus]}</dd>
          </div>
          <div>
            <dt>Mã sự kiện</dt>
            <dd>{event.eventId}</dd>
          </div>
          <div>
            <dt>Ban tổ chức</dt>
            <dd>{event.organizerName || 'Chưa có tên'}</dd>
          </div>
          <div>
            <dt>Dữ liệu đã nhập</dt>
            <dd>
              {event.shows} suất · {event.ticketTypes} hạng vé
            </dd>
          </div>
        </dl>
        {event.sourceStatus === 'partial' && (
          <p>Kiểm tra checkpoint của đợt nhập và dùng lệnh resume trong CLI để tiếp tục.</p>
        )}
        {event.sourceStatus === 'unverified' && (
          <p>Đối chiếu bản ghi nguồn trước khi xử lý. Mã Ticketbox này đã được đăng ký.</p>
        )}
        <div className="ti-heading">
          <h2>Đối soát tồn kho</h2>
          <InventoryStatus event={event} rows={rows} />
        </div>
        {event.eventStatus !== 2 ? (
          <p>Chỉ đối soát các sự kiện đang ở trạng thái đã xuất bản.</p>
        ) : !rows.length ? (
          <p>Chưa nhận được báo cáo. Làm mới danh sách để kiểm tra lại.</p>
        ) : (
          <>
            <p>
              Đối chiếu sức chứa với quỹ vé hoặc số ghế trên máy chủ lúc{' '}
              {formatDateTime(data.checkedAt)}. Chạy verify trong CLI để kiểm tra thêm dữ liệu mở
              bán công khai.
            </p>
            <div className="t-tbl-wrap">
              <table className="t-tbl ti-table">
                <caption className="t-sr">Đối soát theo suất diễn và hạng vé</caption>
                <thead>
                  <tr>
                    {['Suất diễn · Hạng vé', 'Sức chứa', 'Tồn kho cấu hình', 'Kết quả'].map((t) => (
                      <th key={t} scope="col">
                        {t}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {sorted.map((row) => (
                    <tr key={String(row.showId) + ':' + row.ticketTypeId}>
                      <td>
                        <strong>{row.ticketName || 'Chưa có vé'}</strong>
                        <small>{formatDateTime(row.showStartAt ?? undefined)}</small>
                      </td>
                      <td data-label="Sức chứa">{row.capacity ?? '—'}</td>
                      <td data-label="Tồn kho cấu hình">
                        {row.layout === 'Seated'
                          ? row.unitCount + ' ghế'
                          : row.bucketCapacity == null
                            ? '—'
                            : row.bucketCapacity + ' vé'}
                      </td>
                      <td data-label="Kết quả">
                        {row.issues.length ? (
                          <div>
                            {row.issues.map((code) => (
                              <div key={code} className="ti-error">
                                {issues[code] ?? code}
                                <small>{code}</small>
                              </div>
                            ))}
                          </div>
                        ) : (
                          'Khớp'
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
      </div>
    </Modal>
  );
}

export default function TicketboxImportsPage() {
  const [params, setParams] = useSearchParams();
  const [query, setQuery] = useState(params.get('search') ?? '');
  const [refresh, setRefresh] = useState(0);
  const [data, setData] = useState<ImportDashboard>();
  const [error, setError] = useState(false);
  const [loading, setLoading] = useState(true);
  const [detail, setDetail] = useState<ImportEvent>();
  const dataset = params.get('datasetId') ?? '';
  const status = params.get('status') ?? '';
  const search = params.get('search') ?? '';
  const page = params.get('page') ?? '1';
  useEffect(() => setQuery(search), [search]);
  useEffect(() => {
    const controller = new AbortController();
    setDetail(undefined);
    setLoading(true);
    setError(false);
    const request = new URLSearchParams({ page });
    if (dataset) request.set('datasetId', dataset);
    if (status) request.set('status', status);
    if (search) request.set('search', search);
    getImportDashboard(request, controller.signal)
      .then((result) => {
        if (!controller.signal.aborted) setData(result);
      })
      .catch(() => {
        if (!controller.signal.aborted) {
          setError(true);
          setData(undefined);
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [dataset, status, search, page, refresh]);

  function change(key: string, value: string) {
    const next = new URLSearchParams(params);
    next.delete('page');
    if (value) next.set(key, value);
    else next.delete(key);
    setParams(next);
  }
  const reload = () => setRefresh((n) => n + 1);
  const clear = () => {
    setQuery('');
    setParams({});
  };
  const totals = data?.totals;
  return (
    <section className="t-stack ti-page">
      <PageHeader
        title="Nhập từ Ticketbox"
        eyebrow="Vận hành"
        description="Theo dõi tiến độ nhập và kiểm tra tồn kho sau khi xuất bản."
        actions={
          <button className="btn btn-secondary" type="button" disabled={loading} onClick={reload}>
            <RefreshCw size={16} aria-hidden="true" /> Làm mới
          </button>
        }
      />
      <KpiRow>
        <KpiCard
          label="Sự kiện"
          value={loading ? '—' : (totals?.total ?? '—')}
          detail="Theo bộ lọc"
        />
        <KpiCard
          label="Đang nhập"
          value={loading ? '—' : (totals?.partial ?? '—')}
          detail="Chưa đủ cấu trúc"
        />
        <KpiCard
          label="Chưa xác minh"
          value={loading ? '—' : (totals?.unverified ?? '—')}
          detail="Cần kiểm tra nguồn"
        />
        <KpiCard
          label="Đã xuất bản"
          value={loading ? '—' : (totals?.published ?? '—')}
          detail="Có thể đối soát"
        />
      </KpiRow>
      <form
        className="t-filters ti-filters"
        onSubmit={(e) => {
          e.preventDefault();
          change('search', query.trim());
        }}
      >
        <div className="t-fcell">
          <label className="t-lab" htmlFor="ti-query">
            Tìm kiếm
          </label>
          <span className="ti-search">
            <input
              className="form-input"
              type="search"
              id="ti-query"
              value={query}
              maxLength={300}
              placeholder="Tên, mã Ticketbox hoặc BTC"
              onChange={(e) => setQuery(e.target.value)}
            />
            <button type="submit" className="btn btn-primary" aria-label="Tìm sự kiện">
              <Search size={16} aria-hidden="true" />
            </button>
          </span>
        </div>
        <label className="t-fcell">
          <span className="t-lab">Đợt nhập</span>
          <select
            className="form-input"
            value={dataset}
            onChange={(e) => change('datasetId', e.target.value)}
          >
            <option value="">Tất cả đợt nhập</option>
            {dataset && !data?.batches.some((b) => b.datasetId === dataset) && (
              <option value={dataset}>{dataset}</option>
            )}
            {data?.batches.map((b) => (
              <option key={b.datasetId} value={b.datasetId}>
                {b.datasetId} ({b.count})
              </option>
            ))}
          </select>
        </label>
        <label className="t-fcell">
          <span className="t-lab">Trạng thái</span>
          <select
            className="form-input"
            value={status}
            onChange={(e) => change('status', e.target.value)}
          >
            <option value="">Tất cả trạng thái</option>
            {Object.entries(sourceLabels).map(([key, label]) => (
              <option value={key} key={key}>
                {label}
              </option>
            ))}
            <option value="pending">Chờ duyệt</option>
            <option value="published">Đã xuất bản</option>
          </select>
        </label>
        <button type="button" className="btn btn-secondary" onClick={clear}>
          Xóa lọc
        </button>
      </form>
      <div className="t-panel" aria-busy={loading}>
        {loading ? (
          <DataState tone="loading" />
        ) : error || !data ? (
          <DataState
            tone="error"
            title="Không tải được đợt nhập"
            action={
              <button type="button" className="btn btn-secondary" onClick={reload}>
                Thử lại
              </button>
            }
          />
        ) : !data.items.length ? (
          <DataState
            tone="empty"
            title={params.size ? 'Không có sự kiện phù hợp' : 'Chưa có sự kiện Ticketbox'}
            description={
              params.size
                ? 'Thử thay đổi bộ lọc hoặc từ khóa.'
                : 'Sự kiện sẽ xuất hiện khi CLI đăng ký bản nháp với máy chủ.'
            }
          />
        ) : (
          <>
            <div className="t-panel-hd">
              <h2 className="t-panel-t">Danh sách sự kiện</h2>
              <span className="ti-muted">Cập nhật {formatDateTime(data.checkedAt)}</span>
            </div>
            <div className="t-tbl-wrap">
              <table className="t-tbl ti-table">
                <caption className="t-sr">Các sự kiện nhập từ Ticketbox</caption>
                <thead>
                  <tr>
                    {[
                      'Sự kiện · Mã nguồn',
                      'Đợt nhập',
                      'Tiến độ',
                      'Xuất bản',
                      'Tồn kho',
                      'Chi tiết',
                    ].map((t) => (
                      <th scope="col" key={t}>
                        {t}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {data.items.map((event) => (
                    <tr key={event.eventId}>
                      <td>
                        <strong>{event.title}</strong>
                        <small>
                          #{event.sourceId} · {event.shows} suất · {event.ticketTypes} hạng vé
                        </small>
                      </td>
                      <td data-label="Đợt nhập">
                        <div>
                          {event.datasetId}
                          <small>{formatDateTime(event.importedAt)}</small>
                        </div>
                      </td>
                      <td data-label="Tiến độ">
                        <StatusBadge
                          tone={
                            event.sourceStatus === 'complete'
                              ? 'neutral'
                              : event.sourceStatus === 'partial'
                                ? 'info'
                                : 'warning'
                          }
                        >
                          {sourceLabels[event.sourceStatus]}
                        </StatusBadge>
                      </td>
                      <td data-label="Xuất bản">{eventStatusLabel(event.eventStatus)}</td>
                      <td data-label="Tồn kho">
                        <InventoryStatus event={event} rows={rowsFor(event, data)} />
                      </td>
                      <td>
                        <button
                          className="btn btn-secondary"
                          type="button"
                          aria-label={'Xem ' + event.title}
                          onClick={() => setDetail(event)}
                        >
                          Xem
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="ti-pagination">
              <Pagination
                page={data.page}
                pageCount={Math.ceil(data.totals.total / data.pageSize)}
                summary={data.totals.total + ' sự kiện'}
                onChange={(n) => change('page', String(n))}
              />
            </div>
          </>
        )}
      </div>
      {detail && data && <Detail event={detail} data={data} close={() => setDetail(undefined)} />}
    </section>
  );
}
