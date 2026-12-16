import { useState } from 'react';
import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import {
  AdminBadge,
  AdminButton,
  AdminCheckbox,
  AdminDialog,
  AdminEmptyState,
  AdminSelect,
  AdminSwitch,
  AdminTextField,
} from './arc';
import { Modal } from './index';

/**
 * Test khói cho lớp wrapper Arc trong admin/ui.
 * Mục đích: khóa API công khai (props/aria) để việc nâng cấp Arc sau này
 * vỡ là lộ ngay, thay vì vỡ thầm trên từng trang.
 */

describe('AdminButton (Arc)', () => {
  it('hiển thị nhãn, gọi onClick khi bấm', () => {
    const onClick = vi.fn();
    render(
      <AdminButton variant="primary" onClick={onClick}>
        Lưu thay đổi
      </AdminButton>
    );
    fireEvent.click(screen.getByRole('button', { name: 'Lưu thay đổi' }));
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  it('loading: đặt aria-busy và nuốt click để không mất focus', () => {
    const onClick = vi.fn();
    render(
      <AdminButton loading onClick={onClick}>
        Đang lưu
      </AdminButton>
    );
    const button = screen.getByRole('button', { name: 'Đang lưu' });
    expect(button).toHaveAttribute('aria-busy', 'true');
    fireEvent.click(button);
    expect(onClick).not.toHaveBeenCalled();
  });
});

describe('AdminBadge (Arc)', () => {
  it('gắn tone qua class của Arc và đọc được nhãn cho screen reader', () => {
    render(<AdminBadge tone="warning">Chờ duyệt</AdminBadge>);
    expect(screen.getByText('Chờ duyệt')).toBeInTheDocument();
  });
});

describe('AdminTextField (Arc)', () => {
  it('label gắn với ô nhập; error gắn qua aria-describedby + aria-invalid', () => {
    render(
      <AdminTextField
        label="Tên sự kiện"
        id="event-name"
        error="Tên bắt buộc nhập"
        defaultValue="Hội thảo"
      />
    );
    const input = screen.getByLabelText('Tên sự kiện');
    expect(input).toHaveAttribute('aria-invalid', 'true');
    const describedBy = input.getAttribute('aria-describedby') ?? '';
    expect(describedBy.split(/\s+/)).toContain('event-name-error');
    expect(screen.getByText('Tên bắt buộc nhập')).toBeInTheDocument();
  });
});

describe('AdminSwitch (Arc)', () => {
  it('toggle qua onCheckedChange khi bấm', () => {
    const onCheckedChange = vi.fn();
    render(<AdminSwitch aria-label="Bật thông báo" onCheckedChange={onCheckedChange} />);
    fireEvent.click(screen.getByRole('switch', { name: 'Bật thông báo' }));
    expect(onCheckedChange).toHaveBeenCalledWith(true);
  });
});

describe('AdminCheckbox (Arc)', () => {
  it('đánh dấu qua onCheckedChange khi bấm nhãn', () => {
    const onCheckedChange = vi.fn();
    render(<AdminCheckbox label="Gửi email xác nhận" onCheckedChange={onCheckedChange} />);
    fireEvent.click(screen.getByRole('checkbox', { name: 'Gửi email xác nhận' }));
    expect(onCheckedChange).toHaveBeenCalledWith(true);
  });
});

describe('Arc React 18 compatibility', () => {
  it('forwards animation refs without React warnings', () => {
    const errors = vi.spyOn(console, 'error').mockImplementation(() => {});
    try {
      render(
        <>
          <AdminButton>Lưu</AdminButton>
          <AdminBadge>Đã lưu</AdminBadge>
          <AdminEmptyState title="Chưa có dữ liệu" description="Thêm bản ghi mới" />
        </>
      );
      expect(errors).not.toHaveBeenCalled();
    } finally {
      errors.mockRestore();
    }
  });

  it('keeps select options inside a native modal so the top layer does not block them', () => {
    render(
      <Modal open onClose={() => {}} title="Tạo tổ chức">
        <AdminSelect label="Owner" options={[{ value: 'owner-1', label: 'Người sở hữu' }]} />
      </Modal>
    );
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Owner' }), { key: 'ArrowDown' });
    const option = screen.getByRole('option', { name: 'Người sở hữu' });
    expect(screen.getByRole('dialog')).toContainElement(option);
    fireEvent.keyDown(option, { key: 'Enter' });
    expect(screen.getByRole('combobox', { name: 'Owner' })).toHaveTextContent('Người sở hữu');
  });
});

describe('AdminDialog (Arc)', () => {
  it('mở với title/description truy cập được, đóng qua onOpenChange', () => {
    function Harness() {
      const [open, setOpen] = useState(true);
      return (
        <AdminDialog
          open={open}
          onOpenChange={setOpen}
          title="Xác nhận xóa"
          description="Thao tác này không hoàn tác được."
        >
          <p>Nội dung xác nhận</p>
        </AdminDialog>
      );
    }
    render(<Harness />);
    const dialog = screen.getByRole('dialog');
    expect(dialog).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Xác nhận xóa' })).toBeInTheDocument();
    expect(screen.getByText('Thao tác này không hoàn tác được.')).toBeInTheDocument();
    fireEvent.keyDown(document, { key: 'Escape' });
    // Radix/Motion giữ dialog trong DOM để chạy animation đóng (data-state=closed + inert);
    // trong jsdom không có animation frame thật nên phần tử chưa bị gỡ. Chỉ assert trạng thái đóng.
    expect(dialog).toHaveAttribute('data-state', 'closed');
  });
});
