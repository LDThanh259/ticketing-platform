# Direction approved — Admin Ticketbox redesign

> Gate file (skill §Gate文件协议). Bắt buộc có trước khi triển khai bản cuối.
> Ghi lại **nguyên văn** lựa chọn của user, không diễn giải lại.

## Ngày chọn
2026-08 · phiên làm việc với codebase `ticketing-platform` (branch `frontend-map-editor-mapdefinition`)

## Ba hướng đã trình

| | Hướng | Logic | File nháp | Ảnh |
|---|---|---|---|---|
| A | Phá lưới | Roulette rơi Memphis Maximalism → giữ cấu trúc phá lưới, ép palette về brand Ticketbox | `design-demos/direction-a-pha-luoi.html` | `screenshots/a-*.png` |
| B | Hàng dọc | Chuẩn tham chiếu thật: Vercel Dashboard (Geist) — không thẻ, mọi thứ là hàng trong một bề mặt liên tục | `design-demos/direction-b-hang-doc.html` | `screenshots/b-*.png` |
| **C** | **Lưới Vignelli** | Ủy thác cho Massimo Vignelli — lưới là vật liệu, một họ chữ, hairline là cách chia duy nhất, không trang trí | `design-demos/direction-c-luoi-vignelli.html` | `screenshots/c-*.png` |

## ✅ Lựa chọn của user — nguyên văn

> "Mình chọn hướng C — Lưới Vignelli.
> Sau khi mở ảnh chụp cả bốn màn hình của A, B và C, C cho cảm giác nhất quán và rõ ràng
> nhất: bảng quản lý, trang chi tiết và cài đặt đều dùng cùng một hệ lưới, khoảng cách và
> kiểu chữ. Giao diện gọn, dễ quét, và không phụ thuộc vào màu tím để tạo phân cấp.
> A có cá tính mạnh nhưng nhiều lớp chồng lấn khiến nội dung quản trị khó quét hơn.
> B gọn và hiện đại, nhưng màu tím xuất hiện nhiều, đồng thời bản chụp có thanh Tweak
> Panel che một phần nội dung.
> C vẫn có các vấn đề đã nêu trong bảng đo: 33 lượt chữ thiếu tương phản và cỡ nhỏ
> nhất 10px. Nhưng đó là những điểm có thể sửa trong khi giữ nguyên hướng thiết kế.
> Vì vậy, lựa chọn của mình là C làm nền; ưu tiên vá tương phản và cỡ chữ trước."

## Lý do user nêu (dùng làm tiêu chí kiểm tra bản cuối)

1. **Nhất quán xuyên suốt** — bảng, chi tiết, cài đặt dùng cùng một hệ lưới / khoảng
   cách / kiểu chữ. Bản cuối phải giữ được đúng tính chất này, không được vá lỗi
   bằng cách mỗi màn một kiểu.
2. **Gọn, dễ quét** — mật độ thấp, phân cấp bằng kiểu chữ chứ **không** dùng màu tím.
3. **Không chồng lấn** — A bị loại vì lớp chồng làm khó quét. Bản cuối tuyệt đối
   không chồng lấn.
4. **Tweak Panel không được che nội dung** — user nhận ra ở B. Kiểm tra lại ở C.

## Thứ tự ưu tiên user yêu cầu

1. **Vá tương phản** (33 lượt ở 3.54:1 → mục tiêu ≥4.5:1) — ưu tiên cao nhất
2. **Vá cỡ chữ** (sàn 10px → ≥12px) — ưu tiên thứ hai
3. Giữ nguyên hướng thiết kế C cho mọi thứ còn lại

## Ràng buộc bản cuối (cộng thêm những gì đã chốt trước đó)

- Giữ hệ màu Ticketbox dark/green đã khoá; 0 giá trị hue 250-330
- 0 emoji · 0 request ngoài · 0 blur/glassmorphism
- Đủ 4 màn hình, mỗi màn đúng 1 `h1`
- Tweak Panel: Primary color / Font size / Border radius / Density
- Phím tắt: `Ctrl/⌘K` · `G1-4` · `/` · `?` · `Esc`
- 1 file HTML độc lập, ảnh base64, mở `file://` được
- `verify.mjs` phải trả sạch: emoji 0 · ảnh hỏng 0 · tím 0 · contrast 0 lỗi · minFont ≥12
