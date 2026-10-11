import type { ComponentType } from 'react';

export interface AppRoute {
  name: string;
  path: string;
  icon: string;
  component: ComponentType;
  permissionKey?: string;
  /**
   * Mở route khi người dùng có BẤT KỲ mã nào trong danh sách. Dùng khi một màn hỏi cấu hình
   * theo nhiều phạm vi với quyền riêng từng phạm vi (ví dụ cấu hình thông báo dùng chung:
   * admin có quyền system + event-default, ban tổ chức có quyền event) — `permissionKey` chỉ nhận
   * một mã nên không biểu đạt được "bất kỳ". Ưu tiên `permissionKey` nếu cả hai cùng có.
   */
  permissionKeys?: string[];
  secondary?: boolean;
}
