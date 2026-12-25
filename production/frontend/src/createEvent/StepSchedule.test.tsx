import { useState } from 'react';
import { fireEvent, render, screen, within, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { TicketSalesMode } from '../shared/catalogApi';
import StepSchedule from './StepSchedule';
import { duplicateShow, slotFor, type ShowData, type TicketTypeData } from './schedule';
import type { MapSectionDto } from '../shared/mapApi';

const ticket: TicketTypeData = {
  id: 'client-ticket',
  backendId: 'ticket-id',
  revision: 12,
  name: 'Vàng',
  price: 850000,
  capacity: 20,
  minPerOrder: 1,
  maxPerOrder: 4,
  saleStartAt: '2027-03-01T09:00',
  saleEndAt: '2027-03-20T19:00',
  persistedDetails: 'saved',
  seatMapSectionId: 'gold',
  salesMode: TicketSalesMode.Mapped,
  seatDefinitionIds: ['a1', 'a2'],
  image: 'ticket-image',
  description: 'Lối vào A',
};

const source: ShowData = {
  id: 'local-show-1',
  backendId: 'show-1',
  hasShowMap: true,
  mapVersionId: 'map-1',
  startAt: '2027-03-20T19:30',
  endAt: '2027-03-20T21:30',
  ticketTypes: [ticket],
};

function click(name: string) {
  fireEvent.click(screen.getByRole('button', { name }));
}

describe('Suất diễn và hạng vé', () => {
  it('giữ nguyên ngày diễn và đóng bán vào hôm trước khi suất bắt đầu lúc 00:15', () => {
    const next = duplicateShow(
      source,
      { id: 'night', date: '2027-04-01', start: '00:15', end: '02:15' },
      true,
      []
    );
    expect(next.startAt).toBe('2027-04-01T00:15');
    expect(next.ticketTypes[0].saleEndAt).toBe('2027-03-31T23:45');
  });
  it('báo thiếu ghế khi suất có sơ đồ nhưng phân bổ chưa đủ', () => {
    render(<StepSchedule shows={[source]} onChange={vi.fn()} onOpenMapEditor={vi.fn()} />);
    expect(screen.getByText('Còn 1 hạng cần kiểm tra')).toBeInTheDocument();
    expect(
      screen.getByText('Kiểm tra khu vực, ghế và số lượng của 1 hạng vé.')
    ).toBeInTheDocument();
  });
  it('nhân bản hai suất, giữ giá và giờ mở bán, xem trước số vé và lịch đóng bán', () => {
    const onChange = vi.fn();
    const original: ShowData = {
      ...source,
      ticketTypes: [
        ticket,
        { ...ticket, id: 'silver', name: 'Bạc', price: 650000 },
        {
          ...ticket,
          id: 'near',
          name: 'Sát sân khấu',
          capacity: 40,
          price: 550000,
          seatMapSectionId: undefined,
          seatDefinitionIds: undefined,
          salesMode: 0,
          plannedSeatType: 'ga',
        },
        {
          ...ticket,
          id: 'far',
          name: 'Sân sau',
          capacity: 60,
          price: 350000,
          seatMapSectionId: undefined,
          seatDefinitionIds: undefined,
          salesMode: 0,
          plannedSeatType: 'ga',
        },
      ],
    };
    render(<StepSchedule shows={[original]} onChange={onChange} currency="VND" />);
    click('Nhân bản suất');
    expect(screen.getByLabelText('Ngày diễn')).toHaveValue('2027-03-27');
    click('Thêm ngày');
    fireEvent.change(screen.getAllByLabelText('Ngày diễn')[1], { target: { value: '2027-03-31' } });
    expect(screen.getByText('19:00 ngày 31/03/2027')).toBeInTheDocument();
    expect(screen.getByText('+280 vé')).toBeInTheDocument();
    expect(onChange).not.toHaveBeenCalled();
    click('Tạo 2 suất diễn');
    const shows: ShowData[] = onChange.mock.calls[0][0];
    expect(shows[0]).toBe(original);
    expect(shows.map((s) => s.startAt)).toEqual([
      '2027-03-20T19:30',
      '2027-03-27T19:30',
      '2027-03-31T19:30',
    ]);
    expect(new Set(shows.map((s) => s.id)).size).toBe(3);
    const tickets = shows.flatMap((s) => s.ticketTypes);
    expect(new Set(tickets.map((t) => t.id)).size).toBe(12);
    expect(tickets.reduce((n, t) => n + t.capacity, 0)).toBe(420);
    for (const copy of shows.slice(1)) {
      expect(copy.backendId).toBeUndefined();
      expect(copy.hasShowMap).toBeUndefined();
      expect(copy.mapVersionId).toBeUndefined();
      expect(copy.ticketTypes[0]).toMatchObject({
        name: 'Vàng',
        price: 850000,
        capacity: 20,
        maxPerOrder: 4,
        saleStartAt: ticket.saleStartAt,
        saleEndAt: copy.startAt.slice(0, 10) + 'T19:00',
        plannedSeatType: 'seat',
        image: 'ticket-image',
        description: 'Lối vào A',
      });
      expect(copy.ticketTypes[2].plannedSeatType).toBe('ga');
      for (const t of copy.ticketTypes) {
        expect(t.salesMode).toBe(TicketSalesMode.Unconfigured);
        for (const key of [
          'backendId',
          'status',
          'persistedDetails',
          'revision',
          'seatMapSectionId',
          'seatDefinitionIds',
        ])
          expect(t).not.toHaveProperty(key);
      }
    }
  });
  it('chặn ngày trùng, giờ đảo ngược và giờ đóng bán trước giờ mở bán', () => {
    const onChange = vi.fn();
    render(<StepSchedule shows={[source]} onChange={onChange} />);
    click('Nhân bản suất');
    fireEvent.change(screen.getByLabelText('Ngày diễn'), { target: { value: '2027-03-20' } });
    click('Tạo 1 suất diễn');
    expect(screen.getByText(/Đã có suất vào giờ này/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Ngày diễn'), { target: { value: '2027-02-20' } });
    expect(screen.getByText(/phải sau giờ mở bán/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Kết thúc'), { target: { value: '19:00' } });
    click('Tạo 1 suất diễn');
    expect(screen.getByText(/Giờ kết thúc phải sau giờ bắt đầu/)).toBeInTheDocument();
    click('Hủy');
    expect(onChange).not.toHaveBeenCalled();
  });
  it('nhân bản suất qua đêm, giữ giờ đóng bán gốc và GA tự do', () => {
    const overnight = {
      ...source,
      endAt: '2027-03-21T00:30',
      ticketTypes: [
        {
          ...ticket,
          salesMode: TicketSalesMode.GeneralAdmission,
          seatDefinitionIds: undefined,
          seatMapSectionId: undefined,
        },
      ],
    };
    const copy = duplicateShow(overnight, slotFor(overnight, '2027-03-25'), false, []);
    expect(copy.endAt).toBe('2027-04-02T00:30');
    expect(copy.ticketTypes[0].salesMode).toBe(TicketSalesMode.GeneralAdmission);
    expect(copy.ticketTypes[0].saleEndAt).toBe(ticket.saleEndAt);
  });
  it('hiển thị lỗi giới hạn đúng trường, giữ nguyên liên kết và revision sau khi sửa', async () => {
    const onChange = vi.fn();
    render(<StepSchedule shows={[source]} onChange={onChange} currency="VND" />);
    click('Chỉnh sửa vé Vàng');
    const min = screen.getByLabelText('Tối thiểu mỗi đơn');
    fireEvent.change(min, { target: { value: '5' } });
    expect(min).not.toHaveAttribute('aria-invalid', 'true');
    click('Lưu hạng vé');
    expect(min).toHaveAccessibleDescription('Số vé tối thiểu không được vượt quá 4 vé mỗi đơn.');
    await waitFor(() => expect(min).toHaveFocus());
    expect(onChange).not.toHaveBeenCalled();
    fireEvent.change(min, { target: { value: '2' } });
    expect(min).not.toHaveAttribute('aria-invalid', 'true');
    click('Lưu hạng vé');
    expect(onChange.mock.calls[0][0][0].ticketTypes[0]).toMatchObject({
      ...ticket,
      minPerOrder: 2,
    });
  });
  it('tôn trọng suất chỉ định và chỉ mở sơ đồ của suất đang chọn', () => {
    const open = vi.fn();
    const second = {
      ...source,
      id: 'second',
      backendId: 'show-2',
      hasShowMap: false,
      startAt: '2027-03-27T19:30',
      endAt: '2027-03-27T21:30',
    };
    render(
      <StepSchedule
        shows={[source, second]}
        initialShowId="show-2"
        onChange={vi.fn()}
        onOpenMapEditor={open}
      />
    );
    click('Tạo sơ đồ');
    expect(open).toHaveBeenCalledWith('show-2');
    const nav = within(screen.getByRole('navigation', { name: 'Chọn suất diễn' }));
    fireEvent.click(nav.getAllByRole('button')[0]);
    click('Mở sơ đồ');
    expect(open).toHaveBeenLastCalledWith('show-1');
  });
  it('không dùng lại ghế đã gắn cho hạng khác và không chọn ghế tắt', () => {
    const section: MapSectionDto = {
      id: 'gold',
      name: 'Sảnh A',
      type: 1,
      seatCount: 3,
      rows: [
        {
          id: 'a',
          rowLabel: 'A',
          displayOrder: 1,
          seatCount: 3,
          seats: [1, 2, 3, 4].map((i) => ({ id: 'a' + i, seatNumber: String(i), isActive: i < 4 })),
        },
      ],
    };
    const onChange = vi.fn();
    render(
      <StepSchedule
        shows={[source]}
        mapSectionsByShow={{ 'show-1': [section] }}
        onChange={onChange}
      />
    );
    click('Thêm hạng vé');
    fireEvent.change(screen.getByLabelText('Tên hạng vé'), { target: { value: 'Phổ thông' } });
    fireEvent.change(screen.getByLabelText('Khu vực sơ đồ ghế'), { target: { value: 'gold' } });
    expect(screen.getByLabelText('A-1')).toBeDisabled();
    expect(screen.getByLabelText('A-3')).toBeChecked();
    expect(screen.queryByLabelText('A-4')).not.toBeInTheDocument();
    click('Lưu hạng vé');
    expect(onChange.mock.calls[0][0][0].ticketTypes[1]).toMatchObject({
      seatDefinitionIds: ['a3'],
      capacity: 1,
      maxPerOrder: 1,
    });
  });
  it('giữ hạng vé online ở chế độ bán tự do, không có tùy chọn gắn khu', () => {
    function Harness() {
      const [shows, setShows] = useState<ShowData[]>([{ ...source, ticketTypes: [] }]);
      return <StepSchedule offline={false} shows={shows} onChange={setShows} />;
    }
    render(<Harness />);
    click('Thêm hạng vé');
    expect(screen.queryByRole('radio')).not.toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Tên hạng vé'), { target: { value: 'Trực tuyến' } });
    click('Lưu hạng vé');
    expect(screen.getByText('Tự do, không gắn khu')).toBeInTheDocument();
  });
});
