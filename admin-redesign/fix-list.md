# Fix list — lỗi phát hiện ở 3 bản nháp, trạng thái sau khi sửa

> Nguồn: đo bằng `verify.mjs` / `verify-all.mjs` / `smoke.mjs` (Playwright + computed style),
> không phải cảm nhận bằng mắt. Model đang chạy **không nhận input ảnh** nên không thể tự
> soi screenshot — những mục `[cần mắt]` là chỗ phải nhờ người xác nhận bằng trình duyệt.
>
> **Hướng được chọn: C.** Mục 1–3 áp dụng cho hướng C; mục 4–5 dành riêng cho C.

## 1. Sàn cỡ chữ — ✅ ĐÃ SỬA

Spec §5 ghi: nội dung ≥14px, **nhãn/hint ≥12px**. Thực tế ở bản nháp:

| Hướng | Nhỏ nhất | Nội dung vi phạm |
|---|---|---|
| A | **8.25px** | nhãn "CẮT VÉ · 01", "logo nháp" 8.7px, "Ca trực hôm nay" |
| B | **9px** | nhãn trục biểu đồ 0/50/100/150/200, "logo nháp — cần duyệt" |
| C | **10px** | nhãn "NMK", số "7"; "logo nháp — cần duyệt" 11px |

**Đã làm**: bốn rule hardcode 10/11px (`.brand-note`, `.rail-avatar`, `.top-a .dot`, `.avatar`)
chuyển sang thang chữ, kèm sàn cứng trong chính thang —
`--fs-m2: max(12px, calc(var(--fs) - 2px))` — nên dù user kéo Tweak Panel về cỡ nhỏ nhất
(12px) thì nhãn vẫn không bao giờ xuống dưới 12px.
**Xác minh**: kéo `--fs` về min → phần tử nhỏ nhất vẫn **12px**.

## 2. Tương phản dưới WCAG AA — ✅ ĐÃ SỬA

| Hướng | Màu chữ | Tương phản | Số lượng |
|---|---|---|---|
| A | `oklch(0.52 0.03 258)` | 2.95:1 | 27 chỗ |
| B | `oklch(0.52 0.05 317)` | 3.37:1 | 34 chỗ |
| C | `oklch(0.5509 0.0236 265)` | 3.54:1 | 33 chỗ |

Lưu ý: A và B **vừa thiếu tương phản vừa lọt màu cấm** cùng lúc — màu nhạt kiểu này
mắt thường vẫn đọc được, nên rất dễ lọt qua review bằng mắt.

**Đã làm**: nguyên nhân gốc là `--c-dim` trùng đúng token `--tbx-dim: #6b7280` của repo —
audit nội bộ đã tự ghi "dim 3.5:1, chỉ dùng cho hint". Token đó đạt AA-large/UI nhưng
**không đủ cho chữ thường**. Dùng `contrast-math.mjs` dò ngưỡng trên cả 3 nền
(`--c-bg` / `--c-surface` / `--c-raise`) và tính lại cả thang thành lũy tiến đều:

| Bậc | Cũ | Mới | Tương phản trên nền sáng nhất |
|---|---|---|---|
| ink | `#f3f4f6` | giữ nguyên | 13.99:1 |
| muted | `#9ca3af` | `oklch(0.7690 0.0193 263)` `#adb4c1` | 6.07 → 7.41:1 |
| dim | `#6b7280` | `oklch(0.6385 0.0236 265)` `#858c9b` | 3.18 → **4.55:1** |
| cancel | `#e5484d` | `oklch(0.6617 0.1930 23)` `#f25558` | 3.93 → 4.55:1 |
| done | `#417f5a` | `oklch(0.6280 0.0880 156)` `#5a9972` | 3.25 → 4.55:1 |

**Xác minh**: `verify-all.mjs` trả `0` lỗi tương phản trên cả 4 màn, ở 1440/1024/390.

### 2b. Lỗi phụ chỉ lộ ra khi đo TỪNG màn — ✅ ĐÃ SỬA

Bản `verify.mjs` đầu tiên chỉ đo màn đang mở (màn 1), nên bỏ sót:
badge "7" màu `ink` nằm trên nav item đang active cũng nền `ink` → **tương phản 1.00:1,
con số vô hình** — đúng lúc người dùng đang cần đếm số sự kiện chờ duyệt.
Đã đảo màu badge trên nav active. Sau đó mới viết `verify-all.mjs` đo cả 4 màn.

## 3. Rò màu ra ngoài hệ màu bị khoá — ✅ ĐÃ SỬA (hướng C vốn đã sạch)

| Hướng | Giá trị | Hue | Vấn đề |
|---|---|---|---|
| B | `oklch(0.379 0.86 316)` | 316 | **chroma 0.86 gần max** — hồng tím rực, lạc hẳn xanh lá brand |
| A | `oklch(0.1672 0.128 256.6)` | 256 | indigo tối làm khối nền |
| **C** | — | — | **0 giá trị lọt** ✅ |

Hai agent cùng rơi vào vùng hue tím mà spec cấm — trùng vùng với tím Horizon `#6366f1`
(hue ~272) còn nằm trong `admin.css:45-46` của chính repo. Có vẻ chúng tự suy ra
"màu nhấn thứ hai cho trạng thái nguy hiểm" rồi chọn nhầm vùng hue.

**Đã làm**: hướng C không cần sửa bảng màu; nhưng swatch "Xanh trầm" trong Tweak Panel
trỏ tới giá trị cũ đã bị nâng → cập nhật để mọi lựa chọn trong panel đều đạt AA.

## 4. Tràn ngang ở màn hình hẹp — hướng C ✅ sạch

| Hướng | 390px | 1024px |
|---|---|---|
| A | 0 ✅ | 0 ✅ |
| B | **254px** ❌ | 0 |
| **C** | **0** ✅ | **0** ✅ |

## 5. Ngữ nghĩa thẻ tiêu đề — hướng C ✅ sạch

Đo lại bằng bộ lọc hiển thị: C có đúng 1 `h1` mỗi màn và tên đổi đúng
(Tổng quan / Quản lý sự kiện / Chi tiết / Cài đặt). A thì không có cấu trúc tiêu đề.

## 6. Tương tác — 3 lỗi thật phát hiện khi test bằng click, không phải bằng đọc DOM

1. **Lỗi form không tự gỡ.** `setErr` chỉ chạy lúc bấm Lưu, không có handler `input` →
   sửa xong ô vẫn đỏ viền, phải bấm Lưu lần nữa mới biết đã đúng.
   → Tách `checkField(id)` khỏi `validate()`, thêm listener `input` chỉ gỡ lỗi của ô đang bị gắn lỗi
   (không kéo lỗi của các ô khác chưa tới chạm vào).
2. **Phím tắt chết sau khi dùng Tweak Panel.** Lớp chặn "đang gõ" là
   `/^(INPUT|TEXTAREA|SELECT)$/` → nuốt luôn `input[type=range]`, nên sau khi chỉnh
   thanh trượt, `G 1-4` và các phím khác hết tác dụng.
   → Chỉ chặn với ô nhập chữ thật, trừ `range|color|checkbox|radio|button|submit`.
3. **Badge vô hình** (mục 2b).

## 7. Đính chính một cảnh báo sai của chính tôi

Lần đo đầu, `verify.mjs` báo hướng C "cả 4 màn hình đều có tiêu đề *Tổng quan vận hành*",
nghe như màn hình không đổi. **Đó là sai của bộ đo, không phải của hướng C** — bộ đo lấy
node heading đầu tiên trong DOM mà không lọc hiển thị, nên đọc trúng `h1` ẩn của màn 1.
Đo lại có lọc thì C đúng chuẩn. Tương tự, 4 phép thử đầu của `smoke.mjs` "fail" toàn bộ
do bộ chọn sai (`.palette` thay vì `.pal`, `input[type=checkbox]` thay vì `.cbx`, đếm `.err`
rỗng) chứ không phải sản phẩm hỏng.
**Bài học**: đừng báo lỗi của sản phẩm khi chưa loại lỗi của bộ đo.

## 8. Vẫn cần người xác nhận bằng mắt

- Ảnh CC từ Wikimedia có phù hợp làm banner minh hoạ trong bản review này không.
- Mật độ bảng: ngồi 8 tiếng có chịu được không.
- Thang chữ mới `14 : 7.4 : 4.55` có còn giữ được cảm giác phân cấp 3 bậc như bản nháp không —
  khoảng cách giữa `muted` và `dim` bị nén lại (6.07 → 4.55 thay vì 6.07 → 3.18). Đây là cái
  giá phải trả cho việc cả ba bậc đều đạt AA; cần mắt người xác nhận là chấp nhận được.
- Motif "lỗ đục tờ vé" có đọc ra không, hay chỉ là chi tiết trang trí vô nghĩa.

## 1. Sàn cỡ chữ — cả 3 bản đều vi phạm

Spec §5 ghi: nội dung ≥14px, **nhãn/hint ≥12px**. Thực tế:

| Hướng | Nhỏ nhất | Nội dung vi phạm |
|---|---|---|
| A | **8.25px** | nhãn "CẮT VÉ · 01", "logo nháp" 8.7px, "Ca trực hôm nay" |
| B | **9px** | nhãn trục biểu đồ 0/50/100/150/200, "logo nháp — cần duyệt" |
| C | **10px** | nhãn "NMK", số "7"; "logo nháp — cần duyệt" 11px |

**Sửa**: đặt sàn cứng trong CSS — không phần tử nào dưới 12px.
`font-size: max(12px, var(--label-size))`. Nhãn trục biểu đồ cũng phải ≥12px;
nếu chật thì bỏ nhãn trục và để lưới + tooltip thay, không thu nhỏ chữ.

## 2. Tương phản dưới WCAG AA

| Hướng | Màu chữ | Tương phản | Số lượng | AA cần |
|---|---|---|---|---|
| A | `oklch(0.52 0.03 258)` | **2.95:1** | 27 chỗ | 4.5:1 |
| A | `oklch(0.1672 0.128 256.6)` | **1.20:1** | 7 chỗ `[cần mắt]` | 4.5:1 |
| A | `oklch(0.3635 0.0517 264.7)` | 1.51:1 | 5 chỗ `[cần mắt]` | 4.5:1 |
| B | `oklch(0.52 0.05 317)` | **3.37:1** | **34 chỗ** | 4.5:1 |
| B | `oklch(0.579 0.312 317)` | 4.01:1 | 1 chỗ | 4.5:1 |
| C | `oklch(0.5509 0.0236 265)` | **3.54:1** | 33 chỗ | 4.5:1 |

Lưu ý: A và B **vừa thiếu tương phản vừa lọt màu cấm** cùng lúc — màu nhạt kiểu này
mắt thường vẫn đọc được trên màn hình sáng, nên lỗi này rất dễ lọt qua review bằng mắt.

**Sửa**: tính lại toàn bộ bậc chữ phụ bằng `oklch()` từ độ sáng đã kiểm chứng, không cứ
lấy cảm giác "nhìn thấy được trên nền tối". Tiêu chí đặt: mọi chữ thường ≥4.5:1,
chữ lớn ≥3:1. Đo lại bằng `verify.mjs` trước khi bàn giao.

⚠️ Lưu ý: `verify.mjs` ước lượng **theo hướng bảo thủ** — nó bỏ qua nền nửa trong suốt
(alpha ≤ 0.85) và lấy nền đục bên dưới. Nên số đo thấp hơn thực tế một chút, nhưng
khi đạt 4.5:1 thì chắc chắn đạt.

## 3. Rò màu ra ngoài hệ màu bị khoá

Spec §4 khoá palette Ticketbox dark/green. Đo thấy:

| Hướng | Giá trị | Hue | Vấn đề |
|---|---|---|---|
| B | `oklch(0.379 0.86 316)` | 316 | **chroma 0.86 gần max** — hồng tím rực, lạc hẳn xanh lá brand |
| B | `oklch(0.52 0.05 317)` | 317 | 34 chỗ chữ |
| B | `oklch(0.7 0.055 318)` / `0.579 0.312 317` | 317-318 | toàn bộ hệ màu phụ |
| A | `oklch(0.1672 0.128 256.6)` | 256 | indigo tối làm khối nền |
| A | `oklch(0.3635 0.0517 264.7)` | 264 | xám xanh lam |

**Đáng chú ý**: đây đúng là màu tím Horizon sắp tàn `#6366f1` (hue ~272) đang nằm
trong `admin.css:45-46` — có thể agent tự suy ra "màu nhấn thứ hai cho trạng thái
nguy hiểm" rồi chọn nhầm vùng hue. Cần siết lại.

**Sửa**: màu nguy hiểm phải là **đỏ trầm** theo spec §4 (`#e5484d`, oklch ≈ `0.63 0.19 25`),
mọi cảnh báo dùng hue 25-40, tuyệt đối không vào vùng hue 250-330.
Chạy lại `verify.mjs`, mục `purple` phải rỗng.

## 4. Ngữ nghĩa thẻ tiêu đề

Đo lại bằng bộ lọc hiển thị (node ẩn do `display:none` đã gây cảnh báo sai ở lần đo đầu):

| Hướng | Kết quả |
|---|---|
| B | ✅ đúng chuẩn — mỗi màn đúng 1 `h1`, có `h2` cho vùng con |
| C | ✅ đúng chuẩn — `h1` đổi đúng theo màn: Tổng quan / Quản lý sự kiện / Chi tiết / Cài đặt |
| A | ❌ **toàn DOM chỉ có 1 thẻ heading và nó không hiển thị ở màn nào** — không có cấu trúc tiêu đề cho trình đọc màn hình |

**Sửa (nếu chọn A)**: thêm `h1` cho mỗi màn, `h2` cho các vùng con.

## 5. Tràn ngang ở màn hình hẹp

Đo ở 390×844 và 1024×768:

| Hướng | 390px | 1024px |
|---|---|---|
| A | ✅ 0 | ✅ 0 |
| B | ❌ **tràn 254px** | ✅ 0 |
| C | ✅ 0 | ✅ 0 |

**Sửa (nếu chọn B)**: bảng rộng phải cuộn ngang **trong vùng riêng** có `overflow-x:auto`,
không đẩy `document` rộng ra. Đây là lỗi kinh điển của bảng dữ liệu trên mobile.

## 6. Cần người xác nhận bằng mắt

- Các khối indigo tối của hướng A: đây là nền trang trí hay chữ? Nếu là chữ → lỗi nghiêm trọng.
- Nhịp phá lưới của hướng A có gây rối khi nhìn thật không, hay chỉ rối khi mô tả bằng chữ?
- Mật độ bảng hướng B: ngồi 8 tiếng có chịu được không?
- Hướng C: lớp lưới hairline nền có làm nhiễu khi đọc số liệu không?

## 7. Đính chính một cảnh báo sai của chính tôi

Lần đo đầu, bộ `verify.mjs` báo hướng C "cả 4 màn hình đều có tiêu đề *Tổng quan vận hành*",
nghe như màn hình không đổi. **Đó là sai của bộ đo, không phải của hướng C** — bộ đo lấy
node heading đầu tiên trong DOM mà không lọc hiển thị, nên nó đọc trúng `h1` ẩn của màn 1.
Đo lại có lọc thì C đúng chuẩn ở cả 4 màn. Bài học: đừng báo lỗi của sản phẩm khi chưa loại
lỗi của bộ đo.

## 6. Việc chung cho bản cuối

- [ ] Nhúng 6 ảnh base64 → 1 file HTML thật sự độc lập (`inline-assets.mjs`)
- [ ] Xuất 1 file `.html` mở bằng `file://`, 0 request ngoài
- [ ] Kiểm tra responsive ở 390px và 1024px (hiện mới chỉ đo 1440px)
- [ ] `verify.mjs` phải trả: emoji 0 · ảnh hỏng 0 · tím 0 · contrast 0 lỗi · minFont ≥12
