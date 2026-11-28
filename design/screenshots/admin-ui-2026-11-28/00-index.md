# Admin UI — bộ ảnh capture (28/11/2026)

Nguồn: `http://localhost:3000` (Docker Compose local, commit `f5a4e79`, nhánh `feat/checkout-wallet-v2`).
Tài khoản: `bootstrap-admin@ticketing.local` (role `admin`, 20 permission).
Viewport desktop 1440×1000, mobile 390×844. Ảnh `fullPage`.

Chỉ **mở** dialog/menu rồi `Esc` — không submit, không làm đổi dữ liệu.

## Tổng quan
| View | Ảnh |
|---|---|
| Tổng quan | `01-dashboard-00-view.png`, `m-dashboard-mobile.png` |
| Duyệt sự kiện | `02-event-review-00-view.png`, `m-event-review-mobile.png` |

## Tài chính
| View | Ảnh |
|---|---|
| Rà soát thanh toán | `03-payment-review-00-view.png`, `m-payment-review-mobile.png` |
| Chính sách phí | `04-fee-policies-00-view.png`, `04-fee-policies-p3-act1-t-o-b-n-nh-p.png` (dialog tạo bản nháp) |
| Đơn hàng và vé | `05-orders-00-view.png`, `m-orders-mobile.png` |
| Chi trả ban tổ chức | `06-payouts-00-view.png`, `06-payouts-p3-act1-xi-c-m-i-2026-23-1-2027-usd.png` (dialog xuất CSV), `m-payouts-mobile.png` |

## Danh tính
| View | Ảnh |
|---|---|
| Người dùng | `08-users-00-view.png`, `08-users-row1..3-menu.png` (menu hành động từng dòng) |
| Vai trò | `09-roles-00-view.png`, `09-roles-act1-t-o-role.png` (tạo role), `09-roles-act2-s-a.png` (sửa), `09-roles-act3-ph-n-quy-n.png` (phân quyền) |
| Quyền | `10-permissions-00-view.png`, `10-permissions-act1-t-o-quy-n.png` (tạo quyền) |
| Tổ chức | `11-organizations-00-view.png`, `11-organizations-act1-t-o-t-ch-c.png` (tạo tổ chức), `11-organizations-act2..act5-s-a.png` (sửa từng dòng) |
| Thành viên tổ chức | `12-orgs-00-view.png` |

## Thông báo
| View | Ảnh |
|---|---|
| Thông báo | `14-notifications-00-view.png` |
| Cấu hình nội dung | `15-notification-config-00-view.png`, `15-notification-config-act1/act2-xem-tr-c-email.png` (xem trước email) |
| Tùy chọn nhận tin | `16-notification-preferences-00-view.png` |
| Thiết bị nhận tin | `17-device-tokens-00-view.png` |

## Hệ thống
| View | Ảnh |
|---|---|
| Hàng chờ sự kiện | `07-outbox-00-view.png` |
| Nhật ký kiểm toán | `13-audit-00-view.png` |
| Hồ sơ quản trị | `18-profile-00-view.png` |

## Ghi chú
- Trang không có ảnh `act*`: bảng của trang đó không có nút mở modal (chỉ tab/lọc tại chỗ) nên không có trạng thái thêm để chụp.
- Chụp lại: `node .codex-scratch/uicap/capture-admin.mjs` với `PLAYWRIGHT_MODULE`, `CAPTURE_ADMIN_PASSWORD`, `CAPTURE_OUT`; hỗ trợ `ROUTE_LIST`, `ROUTE_FROM/TO`, `CAPTURE_MOBILE=1`.