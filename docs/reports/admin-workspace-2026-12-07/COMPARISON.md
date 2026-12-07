# Ảnh đối chiếu Admin workspace

[Quay lại báo cáo bàn giao](README.md). Cột `.pen` là ảnh xuất từ frame tham chiếu; cột thực thi là Chrome local có nhãn **Dữ liệu minh họa**. Tất cả 18 route có ảnh 1440/1024/390/320px; bảng dưới liên kết desktop/mobile chính.

Ba route dashboard/orders/payment-review dùng scenario `design` có cùng giá trị và trạng thái chính. Những route khác dùng scenario `data` để kiểm tra hồi quy; số lượng và nội dung mẫu có thể khác thiết kế. Không coi bảng này là so sánh pixel trên dữ liệu bằng nhau ở mọi route. [Khác biệt về API và nghiệp vụ](BACKEND-NEXT.md).

| Route | Thiết kế desktop | Thực thi 1440px | Thiết kế mobile | Thực thi 390px |
| --- | --- | --- | --- | --- |
| Tổng quan (`dashboard`) | [GstEu](design/GstEu.png) | [Ảnh](screenshots/comparison-1440-dashboard.png) | [J9MMld](design/J9MMld.png) | [Ảnh](screenshots/comparison-390-dashboard.png) |
| Duyệt sự kiện (`event-review`) | [BxoQJ](design/BxoQJ.png) | [Ảnh](screenshots/1440-event-review.png) | [gaETQ](design/gaETQ.png) | [Ảnh](screenshots/390-event-review.png) |
| Đơn hàng & vé (`orders`) | [RHMhb](design/RHMhb.png) | [Ảnh](screenshots/comparison-1440-orders.png) | [EZiI4](design/EZiI4.png) | [Ảnh](screenshots/comparison-390-orders.png) |
| Rà soát thanh toán (`payment-review`) | [nMNRP](design/nMNRP.png) | [Ảnh](screenshots/comparison-1440-payment-review.png) | [TOtYy](design/TOtYy.png) | [Ảnh](screenshots/comparison-390-payment-review.png) |
| Chính sách phí (`fee-policies`) | [mUe5p](design/mUe5p.png) | [Ảnh](screenshots/1440-fee-policies.png) | [uoG3s](design/uoG3s.png) | [Ảnh](screenshots/390-fee-policies.png) |
| Chi trả ban tổ chức (`payouts`) | [cNUNb](design/cNUNb.png) | [Ảnh](screenshots/1440-payouts.png) | [hB5gz](design/hB5gz.png) | [Ảnh](screenshots/390-payouts.png) |
| Người dùng (`users`) | [gZA2X](design/gZA2X.png) | [Ảnh](screenshots/1440-users.png) | [W0Uz7z](design/W0Uz7z.png) | [Ảnh](screenshots/390-users.png) |
| Vai trò (`roles`) | [EgVNt](design/EgVNt.png) | [Ảnh](screenshots/1440-roles.png) | [rRlhL](design/rRlhL.png) | [Ảnh](screenshots/390-roles.png) |
| Quyền (`permissions`) | [qe68N](design/qe68N.png) | [Ảnh](screenshots/1440-permissions.png) | [nn8mc](design/nn8mc.png) | [Ảnh](screenshots/390-permissions.png) |
| Tổ chức (`organizations`) | [s4ddnT](design/s4ddnT.png) | [Ảnh](screenshots/1440-organizations.png) | [Y57bJ](design/Y57bJ.png) | [Ảnh](screenshots/390-organizations.png) |
| Thành viên tổ chức (`orgs`) | [q0kwsx](design/q0kwsx.png) | [Ảnh](screenshots/1440-orgs.png) | [P3Y6sQ](design/P3Y6sQ.png) | [Ảnh](screenshots/390-orgs.png) |
| Thông báo (`notifications`) | [meiJA](design/meiJA.png) | [Ảnh](screenshots/1440-notifications.png) | [DpHU5](design/DpHU5.png) | [Ảnh](screenshots/390-notifications.png) |
| Cấu hình thông báo (`notification-config`) | [Vb6aT](design/Vb6aT.png) | [Ảnh](screenshots/1440-notification-config.png) | [thkiL](design/thkiL.png) | [Ảnh](screenshots/390-notification-config.png) |
| Tùy chọn thông báo (`notification-preferences`) | [m9y35x](design/m9y35x.png) | [Ảnh](screenshots/1440-notification-preferences.png) | [D27SE](design/D27SE.png) | [Ảnh](screenshots/390-notification-preferences.png) |
| Thiết bị nhận thông báo (`device-tokens`) | [A4eiKy](design/A4eiKy.png) | [Ảnh](screenshots/1440-device-tokens.png) | [bifxN](design/bifxN.png) | [Ảnh](screenshots/390-device-tokens.png) |
| Hàng chờ sự kiện (`outbox`) | [N5JsB](design/N5JsB.png) | [Ảnh](screenshots/1440-outbox.png) | [OBJRK](design/OBJRK.png) | [Ảnh](screenshots/390-outbox.png) |
| Nhật ký kiểm toán (`audit`) | [as1Bx](design/as1Bx.png) | [Ảnh](screenshots/1440-audit.png) | [kcoF7](design/kcoF7.png) | [Ảnh](screenshots/390-audit.png) |
| Hồ sơ quản trị (`profile`) | [SB4GG](design/SB4GG.png) | [Ảnh](screenshots/1440-profile.png) | [KpWGM](design/KpWGM.png) | [Ảnh](screenshots/390-profile.png) |

## Tổng quan — cùng scenario thiết kế

| `.pen` — 1440px | Local — 1440px |
| --- | --- |
| ![Thiết kế Tổng quan](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/GstEu.png) | ![Thực thi Tổng quan](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-1440-dashboard.png) |

| `.pen` — 390px | Local — 390px |
| --- | --- |
| ![Thiết kế Tổng quan](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/J9MMld.png) | ![Thực thi Tổng quan](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-390-dashboard.png) |


## Đơn hàng & vé — cùng scenario thiết kế

| `.pen` — 1440px | Local — 1440px |
| --- | --- |
| ![Thiết kế Đơn hàng & vé](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/RHMhb.png) | ![Thực thi Đơn hàng & vé](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-1440-orders.png) |

| `.pen` — 390px | Local — 390px |
| --- | --- |
| ![Thiết kế Đơn hàng & vé](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/EZiI4.png) | ![Thực thi Đơn hàng & vé](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-390-orders.png) |


## Rà soát thanh toán — cùng scenario thiết kế

| `.pen` — 1440px | Local — 1440px |
| --- | --- |
| ![Thiết kế Rà soát thanh toán](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/nMNRP.png) | ![Thực thi Rà soát thanh toán](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-1440-payment-review.png) |

| `.pen` — 390px | Local — 390px |
| --- | --- |
| ![Thiết kế Rà soát thanh toán](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/design/TOtYy.png) | ![Thực thi Rà soát thanh toán](/D:/ticketing-platform/docs/reports/admin-workspace-2026-12-07/screenshots/comparison-390-payment-review.png) |

## Popup, bàn phím và chữ lớn

| Tình huống | Bằng chứng ảnh |
| --- | --- |
| Drawer mobile với nhóm hiện tại | [390px](screenshots/identity-390-drawer-groups.png) |
| Xác nhận nguy hiểm nhận focus Hủy | [Danh tính](screenshots/identity-390-dangerous-modal.png), [đơn hàng 320px](screenshots/finance-order-confirm-320.png), [bỏ draft phí 320px](screenshots/finance-fee-discard-320.png) |
| Sự kiện: nội dung an toàn, phê duyệt, từ chối | [Nội dung 390px](screenshots/operations-390-event-content.png), [duyệt 1440px](screenshots/operations-1440-event-approve.png), [từ chối 320px](screenshots/operations-320-event-reject.png) |
| Audit và Outbox | [Chi tiết audit](screenshots/operations-1440-audit-detail.png), [bỏ qua 320px](screenshots/operations-320-outbox-dismiss.png), [lịch sử](screenshots/operations-390-outbox-history.png) |
| Thông báo và thiết bị | [Soạn](screenshots/390-notification-compose.png), [chi tiết](screenshots/390-notification-detail.png), [đăng ký thiết bị](screenshots/390-device-register.png) |
| Draft preview và lưu bị chặn trong preview | [Bản nháp](screenshots/390-notification-draft-preview.png), [lưu bị từ chối](screenshots/390-preview-rejected-save.png) |
| Chữ 200% | [Danh tính](screenshots/identity-1440-text-200-percent.png), [cấu hình mobile](screenshots/390-notification-config-text-200.png) |
| Organizer giữ giao diện tối | [Đơn hàng 1440px](screenshots/organizer-1440-orders.png), [xác nhận 320px](screenshots/organizer-320-confirmation.png) |

Kết quả máy đọc và giới hạn kiểm tra được ghi trong [báo cáo bàn giao](README.md). Bộ ảnh minh họa không gửi thao tác ghi tới backend thật.
