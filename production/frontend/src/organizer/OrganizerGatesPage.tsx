import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { PrefixSelect, StatusBadge } from './ui';
import { ExternalLink, Plus } from 'lucide-react';
import { admissionApi } from '../shared/admissionApi';
import { useAuth } from '../shared/auth';
import { ApiError } from '../shared/apiTypes';
import { eventStaffApi } from '../shared/eventStaffApi';
import EventCheckInStats from './EventCheckInStats';
import { catalogApi } from '../shared/catalogApi';
import { DEFAULT_EVENT_TIME_ZONE, formatEventStart, formatInEventZone, zoneLabel } from '../shared/eventTime';
import type { AdmissionGate, AdmissionShow, AdmissionStaffMember, GateAssignment } from '../shared/admissionApi';

const SHOW_STATUS_LABELS: Record<number, string> = { 0: 'Sắp diễn', 1: 'Đang diễn', 2: 'Đã kết thúc' };

/** Suất chưa kết thúc gần nhất; hết suất thì suất đầu tiên. Danh sách đã sắp theo giờ bắt đầu. */
function defaultShowId(shows: AdmissionShow[]): string {
  return (shows.find((show) => show.status === 0 || show.status === 1) ?? shows[0])?.showId ?? '';
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Không thể hoàn tất thao tác. Vui lòng thử lại.';
}

function staffName(member?: AdmissionStaffMember): string {
  if (!member) return 'Nhân viên không còn trong tổ chức';
  return member.displayName?.trim() || member.email?.trim() || 'Nhân viên';
}

const inputClass = 'mt-1 h-10 w-full rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-bg)] px-3 text-sm text-[var(--tbx-ink)] outline-none transition focus:border-[var(--tbx-border-strong)] focus:ring-2 focus:ring-[var(--tbx-focus)]/20';
const actionClass = 'inline-flex min-h-11 items-center justify-center rounded-lg bg-[var(--tbx-accent)] px-4 text-sm font-medium text-[var(--tbx-on-accent)] transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50';

export default function OrganizerGatesPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  // Thống kê check-in dùng API báo cáo: chỉ hiện khi có quyền đó, tránh 403 cho người chỉ quản lý cổng.
  const canReadStats = useAuth().hasPermission('catalog.events.reports.read');
  const [eventTitle, setEventTitle] = useState('Đang tải sự kiện…');
  // Mốc từ API là UTC; hiển thị theo múi giờ của sự kiện như mọi trang khác. Không đọc được
  // sự kiện (thiếu quyền catalog) thì dùng múi giờ mặc định chứ không chặn trang.
  const [timeZone, setTimeZone] = useState(DEFAULT_EVENT_TIME_ZONE);
  const [shows, setShows] = useState<AdmissionShow[]>([]);
  const [staff, setStaff] = useState<AdmissionStaffMember[]>([]);
  const [selectedShowId, setSelectedShowId] = useState('');
  const [gates, setGates] = useState<AdmissionGate[]>([]);
  const [assignments, setAssignments] = useState<GateAssignment[]>([]);
  const [selectedStaffId, setSelectedStaffId] = useState('');
  const [selectedGateId, setSelectedGateId] = useState('');
  const [gateCode, setGateCode] = useState('');
  const [gateName, setGateName] = useState('');
  const [loading, setLoading] = useState(true);
  const [showLoading, setShowLoading] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [baseReloadKey, setBaseReloadKey] = useState(0);
  // Flag bật: chỉ nhân sự sự kiện có vai trò Soát vé (GET /{eventId}/staff). Flag tắt: thành viên BTC.
  const [eventStaffMode, setEventStaffMode] = useState(false);
  const [shiftFrom, setShiftFrom] = useState('');
  const [shiftUntil, setShiftUntil] = useState('');

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    void Promise.all([
      admissionApi.getEventShows(eventId, controller.signal),
      eventStaffApi.listScanners(eventId, controller.signal)
        .then((list) => ({ eventStaff: true, members: list.map((member) => ({ userId: member.userId, email: member.email, displayName: member.displayName })) }))
        .catch(async (err: unknown) => {
          if (!(err instanceof ApiError) || err.status !== 404) throw err;
          return { eventStaff: false, members: await admissionApi.getActiveStaff(controller.signal) };
        }),
    ]).then(([showList, { eventStaff, members }]) => {
      if (controller.signal.aborted) return;
      setEventStaffMode(eventStaff);
      const sorted = [...showList.items].sort((a, b) => a.startAt.localeCompare(b.startAt));
      setEventTitle(showList.eventTitle);
      setShows(sorted);
      setStaff(members);
      setSelectedShowId((current) => sorted.some((show) => show.showId === current)
        ? current
        : defaultShowId(sorted));
    }).catch((err: unknown) => {
      if (!controller.signal.aborted) setError(errorMessage(err));
    }).finally(() => {
      if (!controller.signal.aborted) setLoading(false);
    });
    return () => controller.abort();
  }, [eventId, baseReloadKey]);

  useEffect(() => {
    if (!selectedShowId) {
      setGates([]);
      setAssignments([]);
      return;
    }
    const controller = new AbortController();
    setShowLoading(true);
    setGates([]);
    setAssignments([]);
    setSelectedGateId('');
    setError(null);
    void Promise.all([
      admissionApi.getGates(selectedShowId, controller.signal),
      admissionApi.getAssignments(selectedShowId, controller.signal),
    ]).then(([nextGates, nextAssignments]) => {
      if (controller.signal.aborted) return;
      setGates(nextGates);
      setAssignments(nextAssignments);
      setSelectedGateId((current) => nextGates.some((gate) => gate.id === current && gate.status === 'Active')
        ? current
        : nextGates.find((gate) => gate.status === 'Active')?.id ?? '');
    }).catch((err: unknown) => {
      if (!controller.signal.aborted) setError(errorMessage(err));
    }).finally(() => {
      if (!controller.signal.aborted) setShowLoading(false);
    });
    return () => controller.abort();
  }, [selectedShowId, reloadKey]);

  const activeGateIds = useMemo(() => new Set(
    assignments.filter((assignment) => !assignment.revokedAt && assignment.gateId === selectedGateId)
      .map((assignment) => assignment.staffUserId),
  ), [assignments, selectedGateId]);
  const availableStaff = staff.filter((member) => !activeGateIds.has(member.userId));

  const runAction = useCallback(async (action: () => Promise<unknown>, successText: string) => {
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      await action();
      setNotice(successText);
      setReloadKey((key) => key + 1);
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setBusy(false);
    }
  }, []);

  useEffect(() => {
    if (!eventId) return;
    const controller = new AbortController();
    void Promise.resolve()
      .then(() => catalogApi.getMyEvent(eventId, controller.signal))
      .then((event) => { if (!controller.signal.aborted && event.timeZone) setTimeZone(event.timeZone); })
      .catch(() => undefined);
    return () => controller.abort();
  }, [eventId]);

  const selectedShow = shows.find((show) => show.showId === selectedShowId);
  const gateById = useMemo(() => new Map(gates.map((gate) => [gate.id, gate])), [gates]);
  const staffById = useMemo(() => new Map(staff.map((member) => [member.userId, member])), [staff]);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="gates"
      title={eventTitle}
      subtitle="Cổng soát vé, người được phân công và ứng dụng quét cho ngày diễn."
      onLogout={() => { window.location.href = '/'; }}
      onNavigateAccount={() => navigate('/admin')}
    >
      <WorkspaceState
        loading={loading}
        error={null}
        isEmpty={false}
        emptyTitle=""
        onRetry={() => selectedShowId ? setReloadKey((key) => key + 1) : setBaseReloadKey((key) => key + 1)}
      >
        <div className="space-y-5">
          {notice && <div role="status" className="rounded-lg border border-[var(--tbx-border-strong)] bg-[var(--tbx-surface)] px-4 py-3 text-sm text-[var(--tbx-ink)]">{notice}</div>}
          {error && <div role="alert" className="rounded-lg border border-[var(--tbx-danger-soft)] bg-[var(--tbx-danger-soft)] px-4 py-3 text-sm text-[var(--tbx-danger)]">
            <p>{error}</p>
            <button type="button" className="mt-3 min-h-11 rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-ink)]" onClick={() => selectedShowId ? setReloadKey((key) => key + 1) : setBaseReloadKey((key) => key + 1)}>Thử tải lại</button>
          </div>}

          {/* Design E: chọn suất ở đầu trang, rồi số liệu, rồi cổng (trái) và phân công + ứng dụng quét (phải). */}
          {shows.length === 0 ? (
            <p className="oc-panel p-5 text-sm text-[var(--tbx-muted)]">Sự kiện này chưa có suất diễn để cài đặt cổng.</p>
          ) : (
            <div className="flex flex-wrap items-center gap-3">
              <PrefixSelect id="gate-show" prefix="Suất" aria-label="Suất diễn" value={selectedShowId} onChange={(event) => setSelectedShowId(event.target.value)}>
                {shows.map((show) => (
                  <option key={show.showId} value={show.showId}>
                    {formatEventStart(show.startAt, timeZone)} · {SHOW_STATUS_LABELS[show.status] ?? 'Đã hủy'}
                  </option>
                ))}
              </PrefixSelect>
              {selectedShow && <span className="text-xs text-[var(--tbx-muted)]">Kết thúc {formatInEventZone(selectedShow.endAt, timeZone)} · {zoneLabel(timeZone, selectedShow.endAt)}</span>}
            </div>
          )}

          {canReadStats && <EventCheckInStats eventId={eventId} timeZone={timeZone} />}

          {selectedShowId && (
            <div className="grid items-start gap-5 xl:grid-cols-[minmax(0,1fr)_340px]">
              <section aria-labelledby="gates-title" className="oc-panel overflow-hidden">
                <div className="flex flex-wrap items-start justify-between gap-3 px-5 pb-3 pt-5">
                  <div>
                    <h2 id="gates-title" className="text-base font-semibold text-[var(--tbx-ink)]">Cổng check-in</h2>
                    <p className="mt-0.5 text-xs text-[var(--tbx-muted)]">Nhân viên chỉ thấy cổng đang hoạt động trong ứng dụng quét vé.</p>
                  </div>
                  <span className="text-xs text-[var(--tbx-muted)]">{gates.length} cổng</span>
                </div>

                {showLoading ? <p className="px-5 pb-5 text-sm text-[var(--tbx-muted)]">Đang tải cổng…</p> : gates.length === 0 ? (
                  <p className="mx-5 mb-4 rounded-lg border border-dashed border-[var(--tbx-border-strong)] px-4 py-6 text-center text-sm text-[var(--tbx-muted)]">Chưa có cổng nào cho suất diễn này. Thêm cổng ở dòng bên dưới.</p>
                ) : (
                  <div className="overflow-x-auto">
                    <table className="oc-table min-w-[560px]">
                      <caption className="sr-only">Cổng check-in của suất đang chọn</caption>
                      <thead><tr>
                        <th scope="col">Mã</th>
                        <th scope="col">Tên cổng</th>
                        <th scope="col">Nhân viên</th>
                        <th scope="col">Hoạt động</th>
                      </tr></thead>
                      <tbody>
                        {gates.map((gate) => {
                          const staffCount = assignments.filter((assignment) => !assignment.revokedAt && assignment.gateId === gate.id).length;
                          const active = gate.status === 'Active';
                          return (
                            <tr key={gate.id}>
                              <th scope="row" className="oc-mono font-normal">{gate.code}</th>
                              <td>{gate.name}</td>
                              <td className={staffCount === 0 && active ? 'text-[var(--tbx-warning)]' : 'text-[var(--tbx-text-secondary)]'}>
                                {staffCount === 0 ? 'Chưa phân công' : `${staffCount} nhân viên`}
                              </td>
                              <td>
                                <button
                                  type="button"
                                  role="switch"
                                  aria-checked={active}
                                  aria-label={`${active ? 'Tắt' : 'Bật'} cổng ${gate.code}`}
                                  disabled={busy}
                                  onClick={() => void runAction(() => admissionApi.setGateActive(gate.id, !active), active ? 'Đã tắt cổng.' : 'Đã bật cổng.')}
                                  className={`relative inline-flex h-6 w-11 shrink-0 items-center rounded-full transition-colors disabled:opacity-50 ${active ? 'bg-[var(--tbx-accent)]' : 'bg-[var(--tbx-surface-muted)]'}`}
                                >
                                  <span className={`inline-block h-5 w-5 rounded-full bg-[var(--tbx-bg)] transition-transform ${active ? 'translate-x-[22px]' : 'translate-x-0.5'}`} aria-hidden="true" />
                                </button>
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                )}

                <form className="flex flex-wrap items-end gap-2 border-t border-[var(--tbx-border)] px-5 py-4" aria-label="Thêm cổng" onSubmit={(event) => {
                  event.preventDefault();
                  void runAction(() => admissionApi.createGate(selectedShowId, gateCode.trim(), gateName.trim()), 'Đã tạo cổng check-in.');
                  setGateCode('');
                  setGateName('');
                }}>
                  <div className="w-24">
                    <label htmlFor="gate-code" className="text-xs text-[var(--tbx-muted)]">Mã cổng</label>
                    <input id="gate-code" className={inputClass} maxLength={64} required value={gateCode} onChange={(event) => setGateCode(event.target.value)} placeholder="B1" />
                  </div>
                  <div className="min-w-[180px] flex-1">
                    <label htmlFor="gate-name" className="text-xs text-[var(--tbx-muted)]">Tên cổng</label>
                    <input id="gate-name" className={inputClass} maxLength={128} required value={gateName} onChange={(event) => setGateName(event.target.value)} placeholder="Cổng chính" />
                  </div>
                  <button className={actionClass} type="submit" disabled={busy || showLoading}>
                    Thêm cổng
                    <Plus className="ml-1.5 h-4 w-4" aria-hidden="true" />
                  </button>
                </form>
              </section>

              <div className="min-w-0 space-y-5">
                <section aria-labelledby="assignment-title" className="oc-panel p-5">
                  <h2 id="assignment-title" className="text-base font-semibold text-[var(--tbx-ink)]">Phân công nhân viên</h2>
                  <p className="mt-0.5 text-xs text-[var(--tbx-muted)]">{eventStaffMode
                    ? 'Chỉ nhân sự sự kiện có vai trò Soát vé. Thêm vai trò ở mục Nhân sự sự kiện.'
                    : 'Chọn cổng cho từng thành viên đang hoạt động của tổ chức.'}</p>

                  <form className="mt-4 grid gap-3" onSubmit={(event) => {
                    event.preventDefault();
                    if (!selectedGateId || !selectedStaffId) return;
                    if (shiftFrom && shiftUntil && new Date(shiftUntil) <= new Date(shiftFrom)) {
                      setError('Giờ kết thúc ca phải sau giờ bắt đầu.');
                      return;
                    }
                    void runAction(async () => {
                      await admissionApi.grantAssignment(selectedShowId, selectedGateId, selectedStaffId, {
                        validFrom: shiftFrom ? new Date(shiftFrom).toISOString() : null,
                        validUntil: shiftUntil ? new Date(shiftUntil).toISOString() : null,
                      });
                      setShiftFrom('');
                      setShiftUntil('');
                    }, 'Đã xếp ca cho nhân viên.');
                  }}>
                    <div>
                      <label htmlFor="assignment-staff" className="text-xs text-[var(--tbx-muted)]">Nhân viên</label>
                      <select id="assignment-staff" className={inputClass} value={selectedStaffId} onChange={(event) => setSelectedStaffId(event.target.value)} required>
                        <option value="">Chọn nhân viên</option>
                        {availableStaff.map((member) => <option key={member.userId} value={member.userId}>{staffName(member)}{member.email ? ` · ${member.email}` : ''}</option>)}
                      </select>
                    </div>
                    <div>
                      <label htmlFor="assignment-gate" className="text-xs text-[var(--tbx-muted)]">Cổng đang hoạt động</label>
                      <select id="assignment-gate" className={inputClass} value={selectedGateId} onChange={(event) => setSelectedGateId(event.target.value)} required>
                        <option value="">Chọn cổng</option>
                        {gates.filter((gate) => gate.status === 'Active').map((gate) => <option key={gate.id} value={gate.id}>{gate.code} · {gate.name}</option>)}
                      </select>
                    </div>
                    <div className="grid gap-3 sm:grid-cols-2">
                      <div>
                        <label htmlFor="assignment-from" className="text-xs text-[var(--tbx-muted)]">Bắt đầu ca</label>
                        <input id="assignment-from" type="datetime-local" className={inputClass} value={shiftFrom} onChange={(event) => setShiftFrom(event.target.value)} />
                      </div>
                      <div>
                        <label htmlFor="assignment-until" className="text-xs text-[var(--tbx-muted)]">Kết thúc ca</label>
                        <input id="assignment-until" type="datetime-local" className={inputClass} value={shiftUntil} onChange={(event) => setShiftUntil(event.target.value)} />
                      </div>
                    </div>
                    <p className="-mt-1 text-xs text-[var(--tbx-muted)]">Để trống: bắt đầu ngay, kết thúc khi suất diễn kết thúc. Ca không vượt quá hạn của nhân sự.</p>
                    <button className={actionClass} type="submit" disabled={busy || showLoading || !selectedGateId || !selectedStaffId || availableStaff.length === 0}>Xếp ca</button>
                  </form>
                  {gates.every((gate) => gate.status !== 'Active') && <p className="mt-3 text-xs text-[var(--tbx-warning)]">Hãy tạo hoặc bật một cổng trước khi phân công.</p>}
                  {staff.length === 0 && <p className="mt-3 text-xs text-[var(--tbx-warning)]">{eventStaffMode
                    ? 'Sự kiện chưa có nhân sự nào có vai trò Soát vé.'
                    : 'Tổ chức chưa có thành viên đang hoạt động để phân công.'}</p>}

                  <h3 className="mt-5 border-t border-[var(--tbx-border)] pt-4 text-sm font-semibold text-[var(--tbx-ink)]">Đã phân công</h3>
                  {showLoading ? <p className="mt-3 text-sm text-[var(--tbx-muted)]">Đang tải phân công…</p> : assignments.length === 0 ? (
                    <p className="mt-3 text-sm text-[var(--tbx-muted)]">Chưa có nhân viên nào được phân công.</p>
                  ) : (
                    <ul className="mt-2 divide-y divide-[var(--tbx-border)]">
                      {assignments.map((assignment) => {
                        const gate = gateById.get(assignment.gateId);
                        const revoked = Boolean(assignment.revokedAt);
                        const name = staffName(staffById.get(assignment.staffUserId));
                        return (
                          <li key={assignment.id} className="flex items-center gap-3 py-2.5">
                            <span className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-[var(--tbx-surface-muted)] text-xs font-semibold text-[var(--tbx-ink)]" aria-hidden="true">{name.slice(0, 1).toUpperCase()}</span>
                            <div className="min-w-0 flex-1">
                              <p className="truncate text-sm font-medium text-[var(--tbx-ink)]">{name}</p>
                              <p className="truncate text-xs text-[var(--tbx-muted)]">
                                {gate ? `${gate.code} · ${gate.name}` : 'Cổng đã ngừng sử dụng'}
                                {` · ${formatInEventZone(assignment.validFrom, timeZone)} – ${assignment.validUntil ? formatInEventZone(assignment.validUntil, timeZone) : 'hết suất'}`}
                                {revoked && ` · đã thu hồi ${formatInEventZone(assignment.revokedAt, timeZone)}`}
                              </p>
                            </div>
                            {revoked ? <StatusBadge tone="neutral">Đã thu hồi</StatusBadge> : (
                              <button type="button" className="min-h-9 rounded-lg border border-[var(--tbx-border-strong)] px-3 text-xs font-medium text-[var(--tbx-danger)] transition hover:bg-[var(--tbx-danger-soft)] disabled:opacity-50" disabled={busy} onClick={() => void runAction(() => admissionApi.revokeAssignment(assignment.id), 'Đã thu hồi phân công.')}>Thu hồi</button>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </section>

                <section aria-labelledby="scanner-app-title" className="oc-panel p-5">
                  <h2 id="scanner-app-title" className="text-base font-semibold text-[var(--tbx-ink)]">Ứng dụng quét vé</h2>
                  <p className="mt-1 text-xs leading-relaxed text-[var(--tbx-muted)]">Nhân viên đăng nhập tại trang quét vé, chọn suất và cổng được phân công.</p>
                  <a href="/scanner" target="_blank" rel="noopener" className="mt-4 flex h-10 items-center justify-center gap-2 rounded-[10px] border border-[var(--tbx-border-strong)] text-[13px] font-semibold text-[var(--tbx-ink)] hover:bg-[var(--tbx-surface-elevated)]">
                    Mở trang quét vé
                    <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
                  </a>
                </section>
              </div>
            </div>
          )}
        </div>
      </WorkspaceState>
    </EventWorkspace>
  );
}
