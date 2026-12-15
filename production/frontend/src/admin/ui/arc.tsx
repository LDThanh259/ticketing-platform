import type { ReactNode } from 'react';
// Tên export thật của Arc là Button/Badge/... (không có tiền tố Arc).
// Alias bằng `as` để phần thân file vẫn đọc rõ nguồn gốc.
import { Button as ArcButton } from '../../components/arc/button/button';
import type { ButtonProps as ArcButtonProps } from '../../components/arc/button/button';
import { Badge as ArcBadge } from '../../components/arc/badge/badge';
import type { BadgeProps as ArcBadgeProps } from '../../components/arc/badge/badge';
import { Card as ArcCard } from '../../components/arc/card/card';
import type { CardProps as ArcCardProps } from '../../components/arc/card/card';
import { Input as ArcInput } from '../../components/arc/input/input';
import type { InputProps as ArcInputProps } from '../../components/arc/input/input';
import { Textarea as ArcTextarea } from '../../components/arc/textarea/textarea';
import type { TextareaProps as ArcTextareaProps } from '../../components/arc/textarea/textarea';
import { FormField as ArcFormField } from '../../components/arc/form-field/form-field';
import type { FormFieldProps as ArcFormFieldProps } from '../../components/arc/form-field/form-field';
import { Select as ArcSelect } from '../../components/arc/select/select';
import type { SelectProps as ArcSelectProps } from '../../components/arc/select/select';
import { Checkbox as ArcCheckbox } from '../../components/arc/checkbox/checkbox';
import type { CheckboxProps as ArcCheckboxProps } from '../../components/arc/checkbox/checkbox';
import { Switch as ArcSwitch } from '../../components/arc/switch/switch';
import type { SwitchProps as ArcSwitchProps } from '../../components/arc/switch/switch';
import {
  Dialog as ArcDialog,
  DialogContent as ArcDialogContent,
} from '../../components/arc/dialog/dialog';
import { Pagination as ArcPagination } from '../../components/arc/pagination/pagination';
import type { PaginationProps as ArcPaginationProps } from '../../components/arc/pagination/pagination';
import { Skeleton as ArcSkeleton } from '../../components/arc/skeleton/skeleton';
import type { SkeletonProps as ArcSkeletonProps } from '../../components/arc/skeleton/skeleton';
import { EmptyState as ArcEmptyState } from '../../components/arc/empty-state/empty-state';
import type { EmptyStateProps as ArcEmptyStateProps } from '../../components/arc/empty-state/empty-state';
import { ActionButton as ArcActionButton } from '../../components/arc/action-button/action-button';
import type { ActionButtonProps as ArcActionButtonProps } from '../../components/arc/action-button/action-button';

/**
 * Lớp bọc mỏng (wrapper) quanh Arc UI (uiarc.dev, bản Free/MIT) cho khu admin.
 *
 * Quy ước:
 * - Trang admin KHÔNG import trực tiếp từ `src/components/arc/*`; mọi thứ đi qua
 *   file này để việc thay/tháo Arc chỉ đụng vào một chỗ.
 * - Giữ nguyên API cũ của `admin/ui` (PageHeader, StatusBadge, Pagination, Modal,
 *   Field, ...) để các trang hiện tại không phải sửa hàng loạt. Component Arc mới
 *   được thêm dưới dạng tên rõ ràng, có tiền tố `Arc` ở tầng import này.
 * - Màu sắc/font/bo góc lấy từ cầu nối token trong `shared/tokens.css`
 *   (--tbx-* → token Arc), nên admin vẫn dark + xanh lá như trước.
 *
 * Nguồn Arc: https://uiarc.dev — cài bằng `npx shadcn add @uiarc/<name>`
 * (xem `components.json`). Chỉ dùng item Free; item Pro cần token riêng.
 */

export type AdminButtonVariant = ArcButtonProps['variant'];
export type AdminButtonSize = ArcButtonProps['size'];

/** Nút chuẩn admin trên nền Arc Button (press feedback + loading spinner). */
export function AdminButton(props: ArcButtonProps) {
  return <ArcButton {...props} />;
}

/** Nút hành động async (pending → success) trên nền Arc ActionButton. */
export function AdminActionButton(props: ArcActionButtonProps) {
  return <ArcActionButton {...props} />;
}

export type AdminBadgeTone = ArcBadgeProps['tone'];

/** Badge trạng thái trên nền Arc Badge (tone khớp 1-1 với StatusBadge cũ). */
export function AdminBadge(props: ArcBadgeProps) {
  return <ArcBadge {...props} />;
}

/** Thẻ nội dung trên nền Arc Card (title + description + action + media). */
export function AdminCard(props: ArcCardProps) {
  return <ArcCard {...props} />;
}

export type AdminTextFieldProps = ArcInputProps;

/** Ô nhập một dòng đã có sẵn label/hint/error của Arc Input. */
export function AdminTextField(props: AdminTextFieldProps) {
  return <ArcInput {...props} />;
}

export type AdminTextAreaProps = ArcTextareaProps;

/** Ô nhập nhiều dòng đã có sẵn label/hint/error của Arc Textarea. */
export function AdminTextArea(props: AdminTextAreaProps) {
  return <ArcTextarea {...props} />;
}

/**
 * Giá trị chỉ đọc hiển thị như một ô nhập của Arc (thay thế `<div className="form-input">`
 * của các màn cũ): vẫn là div tĩnh, không tạo thêm tab stop hay textbox cho AT.
 */
export function AdminReadOnlyField({
  children,
  mono = false,
  className,
}: {
  children: ReactNode;
  mono?: boolean;
  className?: string;
}) {
  return (
    <div
      className={className}
      style={{
        display: 'flex',
        alignItems: 'center',
        minHeight: 'var(--control-height-md, 40px)',
        padding: '0 var(--space-3, 12px)',
        border: '1px solid var(--border-strong)',
        borderRadius: 'var(--radius-control)',
        background: 'var(--surface)',
        color: 'var(--foreground)',
        fontSize: mono ? 'var(--t-fs-m1)' : undefined,
      }}
    >
      {children}
    </div>
  );
}

/** Field bọc control tuỳ biến (label + hint + error + đếm ký tự) của Arc FormField. */
export function AdminFormField(props: ArcFormFieldProps) {
  return <ArcFormField {...props} />;
}

export type AdminSelectProps = ArcSelectProps;

/** Select trên nền Arc Select (Radix): nhận danh sách `options` {value,label}. */
export function AdminSelect(props: AdminSelectProps) {
  return <ArcSelect {...props} />;
}

/** Checkbox trên nền Arc Checkbox (Radix, hỗ trợ indeterminate). */
export function AdminCheckbox(props: ArcCheckboxProps) {
  return <ArcCheckbox {...props} />;
}

/** Switch trên nền Arc Switch (Radix) cho các toggle áp dụng ngay. */
export function AdminSwitch(props: ArcSwitchProps) {
  return <ArcSwitch {...props} />;
}

/**
 * Dialog trên nền Arc Dialog (Radix + motion).
 * API: `open`/`onOpenChange`/`title`/`description`/`children`. Khác `Modal`
 * cũ ở chỗ render qua portal và tự lo animation; trang mới nên dùng Dialog,
 * trang cũ giữ Modal cho tới khi chuyển dần.
 */
export function AdminDialog({
  open,
  onOpenChange,
  title,
  description,
  children,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  title: string;
  description?: string;
  children: ReactNode;
}) {
  return (
    <ArcDialog open={open} onOpenChange={onOpenChange}>
      <ArcDialogContent title={title} description={description}>
        {children}
      </ArcDialogContent>
    </ArcDialog>
  );
}

export type AdminPaginationProps = ArcPaginationProps;

/** Phân trang cửa sổ 5 số trên nền Arc Pagination (chỉ là lớp chuyển tiếp props). */
export function AdminPagination(props: AdminPaginationProps) {
  return <ArcPagination {...props} />;
}

export type AdminSkeletonProps = ArcSkeletonProps;

/** Khung xương tải dữ liệu trên nền Arc Skeleton. */
export function AdminSkeleton(props: AdminSkeletonProps) {
  return <ArcSkeleton {...props} />;
}

export type AdminEmptyStateProps = ArcEmptyStateProps;

/** Trạng thái rỗng trên nền Arc EmptyState (thay dần cho DataState tone=empty). */
export function AdminEmptyState(props: AdminEmptyStateProps) {
  return <ArcEmptyState {...props} />;
}
