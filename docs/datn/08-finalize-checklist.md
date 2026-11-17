# Tuần 8 — Hoàn thiện và checklist nghiệm thu

## 1. Đã làm

| Việc | Trạng thái |
|---|---|
| Sửa `OUT_PATH` thành đường dẫn tương đối theo repo | ✅ |
| Thêm `add_figure()` nhúng ảnh thật, giữ `add_figure_placeholder()` cho ảnh chưa có | ✅ |
| Viết lại Chương I (5 mục) | ✅ |
| Viết lại Chương II (6 mục, 3 bảng, 1 hình) | ✅ |
| Viết lại Chương III (7 mục, 3 bảng, 3 hình) | ✅ |
| Viết lại Kết luận / Hạn chế / Hướng phát triển | ✅ |
| Bổ sung 3 tài liệu tham khảo (SignalR, k6, OWASP ASVS) | ✅ |
| Phụ lục A sinh động từ `ENDPOINT-COVERAGE.csv` | ✅ |
| Sửa 3 số dòng lệch trong `TRACEABILITY.md` | ✅ |
| Tạo 3 sơ đồ còn thiếu (kiến trúc, ERD, triển khai) | ✅ |
| Sửa lỗi đánh số hình (3.5) | ✅ |
| Xuất PDF | ✅ 33 trang, 10 ảnh |

## 2. Số liệu sau khi hoàn thiện

| Chỉ số | Trước | Sau |
|---|---:|---:|
| Paragraph | 256 | 294 |
| Bảng | 14 | 14 |
| Hình nhúng | **0** | **10** |
| Caption | 19 | 22 |
| Chỗ chờ ảnh (screenshot) | 9 | 2 |
| Lỗi "minh họa" trong nội dung | 8 | **0** |
| Khẳng định sai (.NET 9, VNPay, cổng 5080) | 5 | **0** |

Số liệu đo trực tiếp trên `DATN-BaoCaoMau.docx` bằng `python-docx`: 294 paragraph, 14 bảng,
10 `inline_shapes`, 22 caption, 10 file trong `word/media/`. Hai chỗ chờ ảnh còn lại là
`Hình C.3` (thanh toán) và `Hình C.4` (vé/QR) — đã có caption và ô `[Chờ chèn ảnh]`.

### 2.1. Xác minh lại các con số trong báo cáo

| Con số trong báo cáo | Nguồn xác minh | Kết quả |
|---|---|---|
| 231 route | `docs/diagrams/usecase/ENDPOINT-COVERAGE.csv` | ✅ đúng 231 dòng dữ liệu |
| 1.383 test method (1.322 `[Fact]` + 61 `[Theory]`, 244 `[InlineData]`) | đếm trên `production/tests/**/*.cs` | ✅ 1322 + 61, InlineData 244 |
| 466 test frontend trong 54 file | đếm trên `production/frontend/src/**/*.test.*` | ✅ 466 / 54 |
| 28 nhóm chức năng, 284 use case | `docs/datn/10-core-usecase-catalog.md` + `uc-full-he-thong.drawio` | ✅ khớp |
| 10 module, 11 DbContext, 67 DbSet | rà soát `production/backend/src/Modules` | ✅ khớp |

Đã soát danh sách điều cấm trong `05-su-that-du-an.md`: **không còn** khẳng định
`.NET 9`, `Keycloak`, `RabbitMQ cho mọi event`, `VNPay đang hoạt động`, `<50 ms`,
`231 endpoint OpenAPI`. Chỗ nói 231 route luôn kèm đúng ngữ cảnh "route riêng biệt",
kèm câu "OpenAPI mới bao phủ 71/231 route".

Đã sửa 1 lỗi thật: đường dẫn `docs/00-tong-quan/kien-trac-tong-the.md` → `kien-truc-tong-the.md`
trong script sinh báo cáo, sau đó sinh lại DOCX và PDF.

## 3. PDF

| Lần | Kết quả |
|---|---|
| Lần đầu | THẤT BẠI — Word COM bị treo (`Documents.Open` timeout 120s), không có LibreOffice/pandoc/xelatex |
| Lần sau | **THÀNH CÔNG** — sau khi mở quyền sandbox đầy đủ, `ExportAsFixedFormat` chạy được |

Đặc điểm bản PDF hiện tại:

| Chỉ số | Giá trị |
|---|---:|
| Số trang | 33 |
| Số ảnh nhúng | 10 (khớp DOCX) |
| Dung lượng | ~1,8 MB |

### Cách xuất lại

Quy trình đúng gồm **hai bước** — cập nhật TOC trước, rồi mới xuất PDF:

```powershell
Get-Process WINWORD -ErrorAction SilentlyContinue | Select-Object Id, MainWindowTitle
# Nếu Word đang mở file khác: KHÔNG gọi $word.Quit() (sẽ đóng luôn tài liệu của người dùng)
$word = New-Object -ComObject Word.Application
$oldAlerts = $word.DisplayAlerts
try {
    $word.DisplayAlerts = 0
    $doc = $word.Documents.Open("F:\Learn\ticketing-platform\docs\DATN-BaoCaoMau.docx", $false, $false)
    for ($i = 1; $i -le $doc.TablesOfContents.Count; $i++) { $doc.TablesOfContents.Item($i).Update() }
    $doc.Fields.Update() | Out-Null
    $doc.Save()
    $doc.ExportAsFixedFormat("F:\Learn\ticketing-platform\docs\DATN-BaoCaoMau.pdf", 17)
    $doc.Close(0)
} finally {
    $word.DisplayAlerts = $oldAlerts
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
}
```

Kết quả lần chạy gần nhất: TOC 39 entry (i, ii, … 1, 2, 3 … 23), 33 trang, PDF 1,83 MB.
Nếu Word không mở được file (thường do còn tiến trình WINWORD giữ lock), kiểm tra
`docs/~$DATN-BaoCaoMau.docx` rồi thử lại. Lưu ý: mở bằng Word sẽ làm DOCX tăng từ 294 lên
332 paragraph vì field TOC được hiện thực hoá thành paragraph — đây là bình thường.

## 3.1. Không chạy được test trong môi trường này

Mục 3.6 của báo cáo hiện ghi **số lượng test đếm được từ source**, không phải kết quả thực thi. Lý do:

| Điều kiện | Thực tế |
|---|---|
| .NET SDK | Máy có 8.0.303 và 9.0.103; **không có SDK 10.0** trong khi mọi project target `net10.0` |
| NuGet restore | `dotnet build` dừng ở *Determining projects to restore...* rồi fail với 0 error — không tải được package |
| Node / npm | Có Node v24.19.0 và `node_modules` đã cài, nhưng chưa chạy `npm test` |

### Cách chạy để lấy số liệu thật

```powershell
# Backend: mỗi suite một process
.\scripts\test.ps1

# Frontend
cd production\frontend
npm test
```

Sau khi có kết quả, cập nhật mục 3.6 và bảng 3.3 trong `scripts/generate_datn_sample.py` rồi sinh lại DOCX.

## 4. Checklist nghiệm thu

### 4.1. Nội dung

- [x] Mỗi khẳng định kỹ thuật có nguồn trong repo hoặc ghi rõ giới hạn
- [x] Không trình bày tính năng mô phỏng/legacy như production
- [x] Không còn khẳng định sai về phiên bản, provider, cổng
- [x] Ghi rõ VNPAY đang hoãn, PayPal là provider MVP
- [x] Ghi rõ NFR là mục tiêu thiết kế, chưa đo
- [x] Ghi rõ số test là số đếm được, không phải kết quả chạy

### 4.2. Hình và bảng

- [x] Đánh số hình liên tục: 2.1, 3.1–3.5, C.1–C.4
- [x] Đánh số bảng: 1, 2, 2.1–2.3, 3.1–3.3, A.1, D.1
- [x] Mỗi hình/bảng có caption
- [x] Mỗi hình có ghi chú nguồn
- [x] Kiểm tra độ phân giải PNG khi in A4 (≥ 150 DPI) — 10/10 ảnh đạt 346–684 DPI
- [x] Kiểm tra bảng không bị tràn lề — 14/14 bảng rộng đúng 6,50 in (= bề rộng text A4)

### 4.3. Còn phải làm thủ công

- [ ] Điền thông tin cá nhân (họ tên, mã SV, lớp, khóa, ngành, GVHD)
- [ ] Dán nhận xét GVHD và phản biện có chữ ký
- [ ] Chụp 4 ảnh còn thiếu: 2 ảnh ở mục 3.4, 2 ảnh Phụ lục C (C.3 thanh toán, C.4 vé/QR)
- [x] Đã chụp 4 ảnh giao diện thật từ Docker Compose (`docs/datn/screenshots/`)
- [x] Cập nhật mục lục (Update Field) — TOC đã cập nhật, PDF 33 trang khớp
- [x] Xuất PDF
- [ ] Kiểm tra quy định trình bày của khoa khi có

## 5. So sánh với tiêu chí hoàn tất trong kế hoạch

| Tiêu chí | Đạt? | Ghi chú |
|---|---|---|
| Mỗi nội dung kỹ thuật có nguồn | ✅ | Có mục "Nguồn" ở cuối các phần |
| Mỗi diagram truy được về file nguồn | ✅ | Ghi trong caption/note |
| Không trình bày mô phỏng như production | ✅ | Có mục Hạn chế + bảng sự thật |
| DOCX/PDF có mục lục, đánh số, chú thích nhất quán | ✅ | DOCX và PDF 33 trang; cần Update Field mục lục |
| Không còn placeholder vô tình | ✅ | Còn 2 chỗ chờ ảnh (C.3, C.4) là có chủ đích |
| Thông tin cá nhân/nhận xét được đánh dấu | ✅ | Giữ `[......]` có chủ đích |

## 6. Commit

| Tuần | Commit |
|---|---|
| 1 | `docs: inventory DATN materials` |
| 2 | `docs: verify DATN project facts` |
| 3 | `docs: audit DATN use case diagrams` |
| 4 | `docs: audit DATN sequence and class diagrams` |
| 5 | `docs: complete DATN chapters I and II` |
| 6 | `docs: complete DATN chapter III design and diagrams` |
| 7 | `docs: complete DATN implementation, security, testing and conclusion` |
| 8 | `docs: finalize DATN report` |
| GĐ 2 | `docs(datn): diagrams, screenshots and demo link record` |
| GĐ 3 | `docs(datn): frozen core usecase catalog` |
| GĐ 4 | `docs(datn): dac ta backend 9 UC cot loi nhom 08/09/10` |