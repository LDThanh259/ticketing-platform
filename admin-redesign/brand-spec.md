# Brand Spec — Ticketbox Admin Redesign

> Asset protocol output (skill §1.a). Ghi lại **asset thật đã lấy**, không chỉ trích màu.
> Nguồn: đọc trực tiếp từ `production/frontend` ngày 2026-08.

## 1. Tên thương hiệu

| Nguồn | Nội dung |
|---|---|
| `index.html:11` | `<title>Ticketbox - Mua vé sự kiện trực tuyến</title>` ✅ chuẩn |
| `components/layout/Footer.tsx:238` | "Công ty TNHH Ticketbox. Mã số doanh nghiệp: 0313258555" ✅ chuẩn |
| `components/ticketbox/Header.tsx:50` | `Ticket<em>Hub</em>` ❌ **lệch — sót lại** |
| `docs/admin-theme-audit.md:4` | gọi Home là "Ticketbox" ✅ |

**Quyết định**: dùng **Ticketbox** toàn bộ prototype. Ghi nhận `Header.tsx:50` là nợ kỹ thuật
cần sửa riêng (không thuộc phạm vi redesign này).

## 2. Logo — ⚠️ KHÔNG CÓ ASSET THẬT

- Repo **không chứa file logo vector/raster nào**.
- Logo "chính thức" hiện tại là **emoji 🎟️** (`Header.tsx:47`) + wordmark chữ.
- Không có press kit, không có brand guideline, không có file trong `files/`.

**Xử lý**: vẽ **mark vé tối giản SVG một màu accent**, đặt cạnh wordmark `Ticketbox`.
Bắt buộc gắn nhãn `logo nháp — cần duyệt` trong bản bàn giao. Không tuyên bố đây là logo
chính thức, không dùng nó cho bất kỳ mục đích thương mại nào.

## 3. Bảng màu thật (đã đọc từ source, không phỏng đoán)

Nguồn chuẩn: `src/shared/tokens.css` (dòng 19-37) + `tailwind.config.ts` (dòng 9-27).

| Token | Hex | Vai trò |
|---|---|---|
| `base.DEFAULT` | `#0d0f10` | nền chính |
| `base.light` | `#111315` | nền phụ |
| `base.card` | `#1a1c1e` | surface |
| `base.cardhover` | `#222528` | elevated |
| `brand.DEFAULT` | `#00e676` | **accent duy nhất** |
| `brand.dark` | `#1fd15a` | accent hover |
| `brand.deep` | `#00c853` | accent pressed |
| `brand.header` | `#0e3d2f` | header brand |
| `blue.brand` | `#00b0ff` | info |
| `muted` | `#9ca3af` | chữ phụ |
| ink / dim | `#f3f4f6` / `#6b7280` | chữ chính / hint |
| border | `rgba(255,255,255,0.08)` | hairline |
| radius | `12px` / `999px` | bo góc |
| shadow | `0 4px 20px rgba(0,0,0,.35)` | card |

Đối chiếu tương phản (số đo trong `admin-theme-audit.md:159`): ink 15.5:1 · muted 6.7:1 ·
accent 10.2:1 trên surface. Đạt WCAG AA.

**Ánh xạ oklch()** để các hướng thiết kế dùng nhất quán:
- accent ≈ `oklch(0.86 0.24 152)` · accent-600 ≈ `oklch(0.78 0.21 150)` ·
  accent-700 ≈ `oklch(0.72 0.19 150)`
- ink ≈ `oklch(0.96 0.004 250)` · muted ≈ `oklch(0.71 0.01 250)` · dim ≈ `oklch(0.55 0.01 250)`
- bg ≈ `oklch(0.18 0.005 200)` · surface ≈ `oklch(0.25 0.005 200)` · elevated ≈ `oklch(0.29 0.005 200)`

## 4. Chữ

`tailwind.config.ts:43-52` → `"Be Vietnam Pro", Inter, Roboto, system-ui, -apple-system,
Segoe UI, sans-serif`. Một họ duy nhất, không font thứ hai trừ số liệu tabular.

## 5. Icon

`lucide-react ^1.31.0` đã là dependency (`package.json`) nhưng **chưa ai dùng** — `routes.ts`
vẫn dùng emoji. Prototype vẽ inline SVG theo đúng đặc tả Lucide (stroke 1.5, 24×24 viewBox)
để file single-file không cần dependency.

## 6. Ảnh — 6 banner sự kiện, đã tải thật

Nguồn: Wikimedia Commons, quyền CC/PD, tải bằng `fetch_images.py`. Xử lý:
resize 560px + JPEG q62 (mozjpeg). Tổng 115 KB cho cả 6.

| File | Nội dung | Giấy phép | Tác giả |
|---|---|---|---|
| `b1.jpg` | Khán giả concert | CC BY 2.0 | Anirudh Koul |
| `b2.jpg` | Vũ đạo sân khấu | CC BY-SA 4.0 | Virtual-Pano |
| `b3.jpg` | Trận bóng đá sân vận động | CC BY-SA 3.0 | Krish Dulal |
| `b4.jpg` | Ban nhạc rock sân khấu ngoài trời | CC BY 2.0 | Shixart1985 |
| `b5.jpg` | Trận boxing | CC BY-SA 4.0 | Ohene okai |
| `b6.jpg` | Sân khấu hài kịch | CC BY-SA 3.0 | Carlos Delgado |

**Tại sao dùng ảnh thật**: công việc của Platform Admin là **duyệt sự kiện** — banner là thứ
họ nhìn để ra quyết định. Bỏ ảnh đi thì thông tin mất thật (đây là tiêu chí "thử thật trung
thực" của Phase 3.5: bỏ ảnh có mất thông tin không → có).
**Không** dùng ảnh cho trang trí, không dùng ảnh stock "lấy cảm hứng", không vẽ SVG mô phỏng
người/sân khấu (AI vẽ SVG người luôn sai tỷ lệ).

## 7. Cấm chỉ định (ban hành cho cả 3 hướng)

| Cấm | Vì sao |
|---|---|
| Tím/indigo `#6366f1` / `#422AFB` | slop Horizon còn sót — `admin.css:45-46`, `theme/styles.ts` |
| Gradient tím | "công thức tech" mặc định của AI, không mang thông tin thương hiệu |
| Emoji làm icon | `routes.ts` dùng emoji cho 17 route — chính xác là tri khai bệnh "không chuyên nghiệp thì dùng emoji" |
| Card bo tròn + viền trái màu | tổ hợp 2020-2024 đã thành nhiễu thị giác |
| Neon glow / glassmorphism lấp lánh | chi tiết rẻ tiền, hỏng hiệu năng (backdrop-filter) |
| Số liệu bịa `$350.4` kiểu Horizon | data slop — không phải dữ liệu Ticketbox |
| Logo không dán nhãn nháp | giả dạng asset chính thức |

## 8. Câu hỏi chưa đóng

- Ticketbox có bộ icon/illustration chính thức riêng không? (chưa tìm thấy trong repo)
- Có brand guideline chính thức (typography scale, spacing scale, tone of voice) không?
  → Tạm dùng quy ước thiết kế phổ quát + token sẵn có. Cần Product Owner xác nhận.
