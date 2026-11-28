"""Kiểm tra nhanh bản DOCX/PDF sau khi sinh lại báo cáo.

Dùng: python scripts/check_datn_report.py
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DOCX = ROOT / "docs" / "DATN-BaoCaoMau.docx"
PDF = ROOT / "docs" / "DATN-BaoCaoMau.pdf"


def check_docx() -> None:
    import docx

    d = docx.Document(str(DOCX))
    text = "\n".join(p.text for p in d.paragraphs)
    for p in d.tables:
        for row in p.rows:
            for c in row.cells:
                text += "\n" + c.text

    print("== DOCX ==")
    print("đoạn văn:", len(d.paragraphs), "| bảng:", len(d.tables),
          "| ảnh:", len(d.inline_shapes))

    ucs = sorted(set(re.findall(r"UC(\d\d-\d\d)\s*—", text)))
    print("use case xuất hiện:", len(ucs))

    old4 = len(re.findall(r"###\s*4\.\s*Bảng dữ liệu liên quan", text))
    old5 = len(re.findall(r"Mapping hành động người dùng", text))
    print("tiêu đề cũ 'Bảng dữ liệu liên quan':", old4, "| 'Mapping hành động':", old5)

    for label, pattern in [
        ("Bảng 4.x Đặc tả use case", r"Bảng 4\.\d+\. Đặc tả use case"),
        ("Hình 4.x Sequence", r"Hình 4\.\d+\. Sequence"),
        ("Bảng 3.x", r"Bảng 3\.\d+\."),
        ("Hình 3.x", r"Hình 3\.\d+\."),
    ]:
        print("  %-28s %d" % (label, len(re.findall(pattern, text))))

    bad = []
    for pat in ["ba chương", "1.383", "466 test", "12 job", "CSRF_INVALID",
                "có rotation và phát hiện tái sử dụng", "dotnet ef database update",
                "lưu raw event"]:
        if pat in text:
            bad.append(pat)
    print("cụm từ cần sửa còn sót:", bad if bad else "không còn")


def check_pdf() -> None:
    try:
        import pymupdf as fitz
    except ImportError:
        print("\n== PDF ==\n(z bỏ qua: chưa có pymupdf)")
        return

    if not PDF.exists():
        print("\n== PDF ==\nkhong tim thay", PDF.name)
        return

    doc = fitz.open(str(PDF))
    pages = [doc[i].get_text() for i in range(doc.page_count)]
    print("\n== PDF ==")
    print("tổng số trang:", doc.page_count)

    def find(pattern, start=0):
        for i in range(start, len(pages)):
            if re.search(pattern, pages[i]):
                return i + 1
        return None

    ch4 = find(r"CHƯƠNG IV")
    concl = find(r"KẾT LUẬN")
    chap3 = find(r"CHƯƠNG III")
    if ch4 and concl:
        print("Chương IV: trang %d → %d (%.0f trang)" % (ch4, concl - 1, concl - ch4))
    if chap3 and ch4:
        print("Chương III: trang %d → %d (%.0f trang)" % (chap3, ch4 - 1, ch4 - chap3))
    if concl:
        print("phần chính (mở đầu → hết kết luận): ~%d trang" % (concl - 6))
        print("   [giới hạn quy định: 150 trang]")

    for pat in ["Bảng dữ liệu liên quan", "Mapping hành động người dùng"]:
        hits = [i + 1 for i, t in enumerate(pages) if pat in t]
        print("  %-32s còn ở trang: %s" % (pat, hits[:5] if hits else "không"))


if __name__ == "__main__":
    if DOCX.exists():
        check_docx()
    else:
        print("chưa có", DOCX)
    check_pdf()
    sys.exit(0)