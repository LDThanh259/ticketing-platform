import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import EventWorkspace, { WorkspaceState } from './EventWorkspace';
import { admissionApi } from '../shared/admissionApi';
import type { AdmissionGate, AdmissionShow, AdmissionStaffMember, GateAssignment } from '../shared/admissionApi';

function formatDate(iso: string): string {
  return new Date(iso).toLocaleString('vi-VN', {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'UTC',
  });
}

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Không thể hoàn tất thao tác. Vui lòng thử lại.';
}

function staffName(member?: AdmissionStaffMember): string {
  if (!member) return 'Nhân viên không còn trong tổ chức';
  return member.displayName?.trim() || member.email?.trim() || 'Nhân viên';
}

const inputClass = 'mt-1.5 h-11 w-full rounded-lg border border-[#374151] bg-[#11151d] px-3 text-sm text-white outline-none transition focus:border-[#22c55e] focus:ring-2 focus:ring-[#22c55e]/20';
const actionClass = 'inline-flex min-h-11 items-center justify-center rounded-lg bg-[#22c55e] px-4 text-sm font-bold text-[#07110a] transition hover:brightness-110 disabled:cursor-not-allowed disabled:opacity-50';

export default function OrganizerGatesPage() {
  const { eventId = '' } = useParams();
  const navigate = useNavigate();
  const [eventTitle, setEventTitle] = useState('Đang tải sự kiện…');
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

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError(null);
    void Promise.all([
      admissionApi.getEventShows(eventId, controller.signal),
      admissionApi.getActiveStaff(controller.signal),
    ]).then(([showList, members]) => {
      if (controller.signal.aborted) return;
      setEventTitle(showList.eventTitle);
      setShows(showList.items);
      setStaff(members);
      setSelectedShowId((current) => showList.items.some((show) => show.showId === current)
        ? current
        : showList.items[0]?.showId ?? '');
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

  const selectedShow = shows.find((show) => show.showId === selectedShowId);
  const gateById = useMemo(() => new Map(gates.map((gate) => [gate.id, gate])), [gates]);
  const staffById = useMemo(() => new Map(staff.map((member) => [member.userId, member])), [staff]);

  return (
    <EventWorkspace
      eventId={eventId}
      activeTab="gates"
      title={eventTitle}
      subtitle="Tạo cổng check-in và phân công nhân viên theo từng suất diễn."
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
          {notice && <div role="status" className="rounded-lg border border-[#22c55e]/30 bg-[#22c55e]/10 px-4 py-3 text-sm text-[#86efac]">{notice}</div>}
          {error && <div role="alert" className="rounded-lg border border-red-500/30 bg-red-500/10 px-4 py-3 text-sm text-red-300">
            <p>{error}</p>
            <button type="button" className="mt-3 min-h-11 rounded-lg border border-red-300/40 px-3 text-xs font-bold text-white" onClick={() => selectedShowId ? setReloadKey((key) => key + 1) : setBaseReloadKey((key) => key + 1)}>Thử tải lại</button>
          </div>}

          <section className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
            <label htmlFor="gate-show" className="block text-sm font-bold text-white">Suất diễn</label>
            {shows.length === 0 ? (
              <p className="mt-2 text-sm text-[#9ca3af]">Sự kiện này chưa có suất diễn để cài đặt cổng.</p>
            ) : (
              <select id="gate-show" className={`${inputClass} max-w-2xl`} value={selectedShowId} onChange={(event) => setSelectedShowId(event.target.value)}>
                {shows.map((show) => (
                  <option key={show.showId} value={show.showId}>
                    {formatDate(show.startAt)} · {show.status === 0 ? 'Sắp diễn' : show.status === 1 ? 'Đang diễn' : show.status === 2 ? 'Đã kết thúc' : 'Đã hủy'}
                  </option>
                ))}
              </select>
            )}
            {selectedShow && <p className="mt-2 text-xs text-[#9ca3af]">Kết thúc: {formatDate(selectedShow.endAt)}</p>}
          </section>

          {selectedShowId && (
            <div className="grid gap-5 xl:grid-cols-2">
              <section className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
                <div className="mb-4 flex items-start justify-between gap-3">
                  <div>
                    <h2 className="text-base font-black text-white">Cổng check-in</h2>
                    <p className="mt-1 text-sm text-[#9ca3af]">Mã và tên sẽ hiển thị cho nhân viên quét vé.</p>
                  </div>
                  <span className="rounded-full bg-[#11151d] px-3 py-1 text-xs font-bold text-[#cbd5e1]">{gates.length} cổng</span>
                </div>

                <form className="grid gap-3 sm:grid-cols-[1fr_1.3fr_auto] sm:items-end" onSubmit={(event) => {
                  event.preventDefault();
                  void runAction(() => admissionApi.createGate(selectedShowId, gateCode.trim(), gateName.trim()), 'Đã tạo cổng check-in.');
                  setGateCode('');
                  setGateName('');
                }}>
                  <div>
                    <label htmlFor="gate-code" className="text-xs font-semibold text-[#cbd5e1]">Mã cổng</label>
                    <input id="gate-code" className={inputClass} maxLength={64} required value={gateCode} onChange={(event) => setGateCode(event.target.value)} placeholder="VD: A1" />
                  </div>
                  <div>
                    <label htmlFor="gate-name" className="text-xs font-semibold text-[#cbd5e1]">Tên cổng</label>
                    <input id="gate-name" className={inputClass} maxLength={128} required value={gateName} onChange={(event) => setGateName(event.target.value)} placeholder="VD: Cổng chính" />
                  </div>
                  <button className={actionClass} type="submit" disabled={busy || showLoading}>Tạo cổng</button>
                </form>

                {showLoading ? <p className="mt-5 text-sm text-[#9ca3af]">Đang tải cổng…</p> : gates.length === 0 ? (
                  <div className="mt-5 rounded-lg border border-dashed border-[#374151] px-4 py-6 text-center text-sm text-[#9ca3af]">Chưa có cổng nào cho suất diễn này.</div>
                ) : (
                  <ul className="mt-5 space-y-2">
                    {gates.map((gate) => (
                      <li key={gate.id} className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-[#303846] bg-[#151922] p-3">
                        <div className="min-w-0">
                          <p className="truncate text-sm font-bold text-white">{gate.name}</p>
                          <p className="mt-0.5 text-xs text-[#9ca3af]">Mã {gate.code}</p>
                        </div>
                        <div className="flex items-center gap-2">
                          <span className={`rounded-full px-2.5 py-1 text-xs font-bold ${gate.status === 'Active' ? 'bg-[#22c55e]/10 text-[#86efac]' : 'bg-[#374151] text-[#cbd5e1]'}`}>
                            {gate.status === 'Active' ? 'Đang hoạt động' : 'Đã tắt'}
                          </span>
                          <button type="button" className="min-h-11 rounded-lg border border-[#374151] px-3 text-xs font-bold text-white transition hover:border-[#22c55e] disabled:opacity-50" disabled={busy} onClick={() => void runAction(() => admissionApi.setGateActive(gate.id, gate.status !== 'Active'), gate.status === 'Active' ? 'Đã tắt cổng.' : 'Đã bật cổng.')}>
                            {gate.status === 'Active' ? 'Tắt cổng' : 'Bật cổng'}
                          </button>
                        </div>
                      </li>
                    ))}
                  </ul>
                )}
              </section>

              <section className="rounded-xl border border-[#1f2937] bg-[#1c212b] p-4 sm:p-5">
                <div className="mb-4">
                  <h2 className="text-base font-black text-white">Phân công nhân viên</h2>
                  <p className="mt-1 text-sm text-[#9ca3af]">Chỉ thành viên đang hoạt động trong tổ chức được chọn.</p>
                </div>

                <form className="grid gap-3 sm:grid-cols-2" onSubmit={(event) => {
                  event.preventDefault();
                  if (!selectedGateId || !selectedStaffId) return;
                  void runAction(() => admissionApi.grantAssignment(selectedShowId, selectedGateId, selectedStaffId), 'Đã phân công nhân viên vào cổng.');
                }}>
                  <div>
                    <label htmlFor="assignment-gate" className="text-xs font-semibold text-[#cbd5e1]">Cổng đang hoạt động</label>
                    <select id="assignment-gate" className={inputClass} value={selectedGateId} onChange={(event) => setSelectedGateId(event.target.value)} required>
                      <option value="">Chọn cổng</option>
                      {gates.filter((gate) => gate.status === 'Active').map((gate) => <option key={gate.id} value={gate.id}>{gate.code} · {gate.name}</option>)}
                    </select>
                  </div>
                  <div>
                    <label htmlFor="assignment-staff" className="text-xs font-semibold text-[#cbd5e1]">Nhân viên</label>
                    <select id="assignment-staff" className={inputClass} value={selectedStaffId} onChange={(event) => setSelectedStaffId(event.target.value)} required>
                      <option value="">Chọn nhân viên</option>
                      {availableStaff.map((member) => <option key={member.userId} value={member.userId}>{staffName(member)}{member.email ? ` · ${member.email}` : ''}</option>)}
                    </select>
                  </div>
                  <button className={`${actionClass} sm:col-span-2`} type="submit" disabled={busy || showLoading || !selectedGateId || !selectedStaffId || availableStaff.length === 0}>Phân công</button>
                </form>
                {gates.every((gate) => gate.status !== 'Active') && <p className="mt-3 text-xs text-amber-300">Hãy tạo hoặc bật một cổng trước khi phân công.</p>}
                {staff.length === 0 && <p className="mt-3 text-xs text-amber-300">Tổ chức chưa có thành viên đang hoạt động để phân công.</p>}

                <div className="mt-5 border-t border-[#303846] pt-4">
                  <h3 className="text-sm font-bold text-white">Danh sách phân công</h3>
                  {showLoading ? <p className="mt-3 text-sm text-[#9ca3af]">Đang tải phân công…</p> : assignments.length === 0 ? (
                    <p className="mt-3 rounded-lg border border-dashed border-[#374151] px-4 py-5 text-center text-sm text-[#9ca3af]">Chưa có nhân viên nào được phân công.</p>
                  ) : (
                    <ul className="mt-3 space-y-2">
                      {assignments.map((assignment) => {
                        const gate = gateById.get(assignment.gateId);
                        const revoked = Boolean(assignment.revokedAt);
                        return (
                          <li key={assignment.id} className="flex flex-wrap items-center justify-between gap-3 rounded-lg border border-[#303846] bg-[#151922] p-3">
                            <div className="min-w-0">
                              <p className="truncate text-sm font-bold text-white">{staffName(staffById.get(assignment.staffUserId))}</p>
                              <p className="mt-0.5 truncate text-xs text-[#9ca3af]">{gate ? `${gate.code} · ${gate.name}` : 'Cổng đã ngừng sử dụng'}</p>
                              {revoked && <p className="mt-1 text-xs text-[#9ca3af]">Đã thu hồi {formatDate(assignment.revokedAt!)}</p>}
                            </div>
                            {revoked ? <span className="rounded-full bg-[#374151] px-2.5 py-1 text-xs font-bold text-[#cbd5e1]">Đã thu hồi</span> : (
                              <button type="button" className="min-h-11 rounded-lg border border-red-400/40 px-3 text-xs font-bold text-red-300 transition hover:bg-red-400/10 disabled:opacity-50" disabled={busy} onClick={() => void runAction(() => admissionApi.revokeAssignment(assignment.id), 'Đã thu hồi phân công.')}>Thu hồi</button>
                            )}
                          </li>
                        );
                      })}
                    </ul>
                  )}
                </div>
              </section>
            </div>
          )}
        </div>
      </WorkspaceState>
    </EventWorkspace>
  );
}
