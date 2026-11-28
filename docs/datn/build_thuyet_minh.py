# -*- coding: utf-8 -*-
"""Dựng bản thuyết minh ĐATN hoàn chỉnh:
   nội dung lấy từ docs/DATN-BaoCaoMau.docx, chuẩn hoá theo Mẫu ĐATN-14 (Quy định ĐATN HUCE 2026).
"""
import shutil
from docx import Document
from docx.shared import Pt, Cm, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.oxml.ns import qn
from docx.oxml import OxmlElement

SRC = r"F:\Learn\ticketing-platform\docs\DATN-BaoCaoMau.docx"
OUT = r"F:\Learn\ticketing-platform\docs\datn\Thuyet-minh-DATN_0321067_LeDucThanh.docx"
FONT = "Times New Roman"

shutil.copyfile(SRC, OUT)
doc = Document(OUT)


def style_run(run, size=13, bold=False):
    run.font.name = FONT
    run.font.size = Pt(size)
    run.bold = bold
    run.font.color.rgb = RGBColor(0, 0, 0)
    rpr = run._element.get_or_add_rPr()
    rf = rpr.find(qn("w:rFonts"))
    if rf is None:
        rf = OxmlElement("w:rFonts")
        rpr.append(rf)
    for a in ("w:ascii", "w:hAnsi", "w:cs", "w:eastAsia"):
        rf.set(qn(a), FONT)


def set_text(par, text):
    """Giữ định dạng run đầu, thay toàn bộ nội dung đoạn."""
    runs = par.runs
    if not runs:
        style_run(par.add_run(text))
        return
    runs[0].text = text
    for r in runs[1:]:
        r._element.getparent().remove(r._element)


# ---------- 1. Thông tin sinh viên ----------
COVER = {
    "KHOA …": "KHOA CÔNG NGHỆ THÔNG TIN",
    "Sinh viên: [Họ và tên]": "Sinh viên: Lê Đức Thành",
    "Mã SV: [......]    Lớp: [......]": "Mã SV: 0321067    Lớp: 67CNPM",
    "Khóa: [......]    Ngành: [......]": "Khóa: 67    Ngành: Công nghệ thông tin",
    "Giảng viên hướng dẫn: [......]": "Giảng viên hướng dẫn: Phan Hữu Trung",
    "Sinh viên thực hiện: [Họ và tên]    Mã SV: [......]    Lớp: [......]":
        "Sinh viên thực hiện: Lê Đức Thành    Mã SV: 0321067    Lớp: 67CNPM",
    "Tôi tên là: [Họ và tên], sinh viên lớp [......], mã sinh viên [......], khóa [......], "
    "ngành [......], Trường Đại học Xây dựng Hà Nội.":
        "Tôi tên là: Lê Đức Thành, sinh viên lớp 67CNPM, mã sinh viên 0321067, khóa 67, "
        "ngành Công nghệ thông tin, Trường Đại học Xây dựng Hà Nội.",
}
for p in doc.paragraphs:
    key = p.text.strip()
    if key in COVER:
        set_text(p, COVER[key])
    elif key.startswith("Mẫu báo cáo — thay"):
        p._element.getparent().remove(p._element)   # xoá dòng hướng dẫn của mẫu
    elif key.startswith("Danh mục hình được sinh tự động") or key.startswith("Danh mục bảng được sinh tự động"):
        p._element.getparent().remove(p._element)   # ghi chú kỹ thuật của mẫu

# ---------- 2. Bảng Nhiệm vụ ĐATN (Mẫu ĐATN-01) ----------
TASK = {
    "Họ và tên sinh viên": "Lê Đức Thành",
    "Mã SV": "0321067",
    "Lớp": "67CNPM",
    "Khóa": "67",
    "Ngành/Chuyên ngành": "Công nghệ thông tin / Công nghệ phần mềm",
    "Hệ đào tạo": "B7",
    "Khoa": "Công nghệ thông tin",
    "Nhóm chuyên môn": "—",
    "GV hướng dẫn": "Phan Hữu Trung",
    "Email/ĐT": "—",
    "Thời gian thực hiện": "08/2026 – 11/2026",
    "Đợt ĐATN": "1",
}
for t in doc.tables:
    for row in t.rows:
        cells = row.cells
        if len(cells) < 4:
            continue
        for li, vi in ((0, 1), (2, 3)):
            label = cells[li].text.strip()
            if label in TASK and cells[vi].text.strip() in ("[......]", ""):
                cell = cells[vi]
                par = cell.paragraphs[0]
                runs = par.runs
                if runs:
                    runs[0].text = TASK[label]
                    for r in runs[1:]:
                        r._element.getparent().remove(r._element)
                else:
                    style_run(par.add_run(TASK[label]))

# ---------- 3. Danh sách ký hiệu, chữ viết tắt (Mẫu ĐATN-14) ----------
target = None
for p in doc.paragraphs:
    if p.style.name == "Heading 1" and p.text.strip().upper().startswith("CHƯƠNG I"):
        target = p
        break

if target is not None:
    h = doc.add_paragraph(style="Heading 1")
    style_run(h.add_run("DANH SÁCH CÁC KÝ HIỆU, CHỮ VIẾT TẮT"), 14, True)
    h.paragraph_format.page_break_before = True
    h.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    target._p.addprevious(h._p)

    rows = [("Ký hiệu", "Nội dung", "Ý nghĩa trong đề tài"),
            ("API", "Application Programming Interface", "Giao diện trao đổi dữ liệu giữa các thành phần"),
            ("BFF", "Backend for Frontend", "Phiên trung gian giữa frontend và backend"),
            ("CLO", "Course Learning Outcome", "Chuẩn đầu ra học phần"),
            ("CSRF", "Cross-Site Request Forgery", "Kỹ thuật tấn công giả mạo yêu cầu"),
            ("DTO", "Data Transfer Object", "Đối tượng truyền dữ liệu"),
            ("EF Core", "Entity Framework Core", "ORM của .NET"),
            ("ERD", "Entity Relationship Diagram", "Sơ đồ quan hệ thực thể"),
            ("GA", "General Admission", "Vé vào cửa không chỗ ngồi cố định"),
            ("JWT", "JSON Web Token", "Dạng token xác thực"),
            ("MFA", "Multi-Factor Authentication", "Xác thực đa yếu tố"),
            ("MVP", "Minimum Viable Product", "Sản phẩm khả dụng tối thiểu"),
            ("OIDC", "OpenID Connect", "Giao thức xác thực danh tính"),
            ("ORM", "Object Relational Mapping", "Ánh xạ đối tượng và dữ liệu quan hệ"),
            ("RBAC", "Role Based Access Control", "Kiểm soát truy cập theo vai trò"),
            ("REST", "Representational State Transfer", "Phong cách thiết kế giao diện tài nguyên"),
            ("RPO/RTO", "Recovery Point/Time Objective", "Mục tiêu điểm và thời gian phục hồi"),
            ("SLA", "Service Level Agreement", "Cam kết mức dịch vụ"),
            ("SPA", "Single Page Application", "Ứng dụng trang đơn"),
            ("UC", "Use Case", "Ca sử dụng"),
            ("UML", "Unified Modeling Language", "Ngôn ngữ mô hình hóa thống nhất"),
            ("UUID", "Universally Unique Identifier", "Định danh duy nhất dùng cho phần lớn thực thể")]
    t = doc.add_table(rows=len(rows), cols=3)
    try:
        t.style = "Table Grid"
    except KeyError:
        pass
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, row in enumerate(rows):
        for j, val in enumerate(row):
            cell = t.cell(i, j)
            cell.text = ""
            par = cell.paragraphs[0]
            par.paragraph_format.first_line_indent = Cm(0)
            par.paragraph_format.line_spacing = 1.0
            par.paragraph_format.space_before = Pt(0)
            par.paragraph_format.space_after = Pt(0)
            style_run(par.add_run(val), 12, bold=(i == 0))
            cell.width = Cm([2.4, 6.0, 7.1][j])
    for row in t.rows:
        for j, w in enumerate([2.4, 6.0, 7.1]):
            row.cells[j].width = Cm(w)
    target._p.addprevious(t._tbl)

doc.save(OUT)
print("saved:", OUT)