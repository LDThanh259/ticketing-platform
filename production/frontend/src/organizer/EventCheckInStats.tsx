import { useEffect, useState } from 'react';
import { formatInEventZone } from '../shared/eventTime';
import { organizerApi } from '../shared/organizerApi';
import type { OrganizerCheckInOperations } from '../shared/organizerApi';

/**
 * Thống kê check-in của một sự kiện (design E): ô số liệu và các bảng theo cổng, nhân viên, kết quả
 * quét, giờ. Nằm ở mục "Check-in & cổng" chứ không ở Báo cáo. API cần quyền xem báo cáo, nên trang
 * gọi chỉ hiện khối này khi người dùng có quyền đó.
 */
export default function EventCheckInStats({ eventId, timeZone }: { eventId: string; timeZone?: string }) {
  const [data, setData] = useState<OrganizerCheckInOperations | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reload, setReload] = useState(0);

  useEffect(() => {
    if (!eventId) return;
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    organizerApi.getEventCheckInOperations(eventId, controller.signal)
      .then((summary) => { if (!controller.signal.aborted) setData(summary); })
      .catch((reason: unknown) => {
        if (!controller.signal.aborted) setError(reason instanceof Error ? reason.message : 'Không thể tải thống kê check-in.');
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [eventId, reload]);

  if (!data) {
    return (
      <section aria-label="Thống kê check-in" className="oc-panel p-5 text-sm text-[var(--tbx-muted)]">
        {loading ? <p role="status">Đang tải thống kê check-in…</p> : (
          <p role="alert" className="text-[var(--tbx-warning)]">
            {error ?? 'Chưa có dữ liệu check-in.'}{' '}
            <button type="button" onClick={() => setReload((value) => value + 1)} className="underline">Thử lại</button>
          </p>
        )}
      </section>
    );
  }

  return (
    <section aria-label="Thống kê check-in" className="space-y-4">
      {error && <p role="alert" className="text-xs text-[var(--tbx-warning)]">{error}</p>}
      <dl className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        {([
          ['Cổng hoạt động', `${data.activeGateCount} / ${data.configuredGateCount}`, 'Trên mọi suất diễn'],
          ['Nhân viên được phân công', data.assignedStaffCount.toLocaleString('vi-VN'), 'Đang có phân công'],
          ['Quét lỗi (7 ngày)', data.failedScansLast7Days.toLocaleString('vi-VN'), `Lưu ${data.scanAttemptRetentionDays} ngày`],
          ['Quét trùng (7 ngày)', data.duplicateScansLast7Days.toLocaleString('vi-VN'), 'Vé quét lại lần hai'],
        ] as const).map(([label, value, hint]) => (
          <div key={label} className="oc-panel p-5">
            <dt className="text-[13px] text-[var(--tbx-muted)]">{label}</dt>
            <dd className="oc-mono mt-1 text-[28px] font-bold leading-tight text-[var(--tbx-ink)]">{value}</dd>
            <dd className="mt-1 text-xs text-[var(--tbx-muted)]">{hint}</dd>
          </div>
        ))}
      </dl>
      <details className="oc-panel group p-5">
        <summary className="cursor-pointer text-sm font-semibold text-[var(--tbx-ink)]">Chi tiết lượt check-in theo cổng, nhân viên và giờ</summary>
        <div className="mt-4 grid gap-4 xl:grid-cols-2">
          <CheckInBreakdown title="Theo cổng · toàn thời gian" empty="Chưa có cổng hoặc lượt check-in." rows={data.byGate.map((gate) => ({ key: gate.gateId, label: `${gate.name || gate.code}${gate.active ? '' : ' · ngừng hoạt động'}`, count: gate.checkedInCount }))} />
          <CheckInBreakdown title="Theo nhân viên · toàn thời gian" empty="Chưa có lượt check-in theo nhân viên." rows={(data.byStaff ?? []).map((staff) => ({ key: staff.staffLabel, label: staff.staffLabel, count: staff.checkedInCount }))} />
          <CheckInBreakdown title={`Kết quả quét · ${data.scanAttemptRetentionDays} ngày gần nhất`} empty="Không có lần quét trong thời gian lưu audit." rows={(data.byOutcomeLast7Days ?? []).map((outcome) => ({ key: outcome.outcome, label: checkInOutcomeLabel(outcome.outcome), count: outcome.scanCount }))} />
          <CheckInBreakdown title="Theo giờ · 24 giờ gần nhất" empty="Chưa có lượt check-in trong 24 giờ qua." rows={data.byHourLast24Hours.map((hour) => ({ key: hour.hourUtc, label: formatInEventZone(hour.hourUtc, timeZone), count: hour.checkedInCount }))} />
        </div>
        <p className="mt-4 text-xs leading-relaxed text-[var(--tbx-muted)]">Check-in theo cổng và nhân viên là tổng lượt được chấp nhận. Kết quả quét chỉ lưu trong {data.scanAttemptRetentionDays} ngày theo chính sách audit của hệ thống.</p>
      </details>
    </section>
  );
}

function CheckInBreakdown({ title, empty, rows }: { title: string; empty: string; rows: { key: string; label: string; count: number }[] }) {
  return (
    <section className="min-w-0 rounded-[10px] border border-[var(--tbx-border)] p-4">
      <h3 className="text-sm font-semibold text-[var(--tbx-ink)]">{title}</h3>
      {rows.length === 0 ? <p className="mt-3 text-xs text-[var(--tbx-muted)]">{empty}</p> : (
        <ul className="mt-3 divide-y divide-[var(--tbx-border)]">
          {rows.map((row) => <li key={row.key} className="flex min-h-10 items-center justify-between gap-4 py-2 text-[13px]"><span className="min-w-0 break-words text-[var(--tbx-text-secondary)]">{row.label}</span><span className="oc-mono shrink-0 text-[var(--tbx-ink)]">{row.count.toLocaleString('vi-VN')}</span></li>)}
        </ul>
      )}
    </section>
  );
}

function checkInOutcomeLabel(outcome: string): string {
  const labels: Record<string, string> = {
    Accepted: 'Được chấp nhận', Replayed: 'Lặp lại cùng yêu cầu', AlreadyUsed: 'Vé đã check-in',
    InvalidToken: 'Mã QR không hợp lệ', ExpiredToken: 'Mã QR hết hạn', WrongShow: 'Sai suất diễn',
    Revoked: 'Vé đã thu hồi', ShowCancelled: 'Suất diễn đã hủy', Forbidden: 'Không có quyền quét',
    RateLimited: 'Vượt giới hạn quét', ValidationError: 'Dữ liệu quét không hợp lệ',
    QrKeysUnavailable: 'Không xác minh được khóa QR', IdempotencyKeyReused: 'Khóa yêu cầu đã dùng với dữ liệu khác',
    IdempotencyInProgress: 'Lượt quét đang được xử lý', Unauthenticated: 'Phiên nhân viên không hợp lệ',
  };
  return labels[outcome] ?? outcome;
}
