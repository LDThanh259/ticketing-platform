# -*- coding: utf-8 -*-
"""
Sinh báo cáo mẫu DATN (DOCX) theo Mẫu ĐATN-14 trong D:\\Downloads\\DATN.docx.

Output: D:\\ticketing-platform\\docs\\DATN-BaoCaoMau.docx

Yêu cầu: Python 3.14 + python-docx 1.2.0 (đã cài trong môi trường).
"""

from docx import Document
from docx.shared import Pt, Cm, Mm, RGBColor
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.style import WD_STYLE_TYPE
from docx.oxml.ns import qn
from docx.oxml import OxmlElement
from pathlib import Path
import csv
import json
import os

from datn_usecase_docx import render_usecase_chapter
from collections import Counter

FONT = "Times New Roman"
BLACK = RGBColor(0, 0, 0)
GRAY = RGBColor(0x59, 0x59, 0x59)
DARK = RGBColor(0x1F, 0x1F, 0x1F)

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_PATH = REPO_ROOT / "docs" / "DATN-BaoCaoMau.docx"
FIG_DIR = REPO_ROOT / "docs" / "datn" / "figures"


# ---------------------------------------------------------------------------
# Font / style helpers
# ---------------------------------------------------------------------------

def set_font(run, size=13, bold=False, italic=False, color=None):
    run.font.name = FONT
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.get_or_add_rFonts()
    rfonts.set(qn("w:ascii"), FONT)
    rfonts.set(qn("w:hAnsi"), FONT)
    rfonts.set(qn("w:eastAsia"), FONT)
    rfonts.set(qn("w:cs"), FONT)
    run.font.size = Pt(size)
    run.bold = bold
    run.italic = italic
    if color is not None:
        run.font.color.rgb = color


def style_font(style, size, bold=False, italic=False, color=BLACK):
    style.font.name = FONT
    style.font.size = Pt(size)
    style.font.bold = bold
    style.font.italic = italic
    style.font.color.rgb = color
    rpr = style.element.get_or_add_rPr()
    rfonts = rpr.get_or_add_rFonts()
    rfonts.set(qn("w:ascii"), FONT)
    rfonts.set(qn("w:hAnsi"), FONT)
    rfonts.set(qn("w:eastAsia"), FONT)
    rfonts.set(qn("w:cs"), FONT)


def setup_styles(doc):
    normal = doc.styles["Normal"]
    style_font(normal, 13)
    pf = normal.paragraph_format
    pf.line_spacing = 1.3
    pf.space_before = Pt(0)
    pf.space_after = Pt(0)
    pf.alignment = WD_ALIGN_PARAGRAPH.JUSTIFY
    pf.first_line_indent = Cm(1.0)

    h1 = doc.styles["Heading 1"]
    style_font(h1, 14, bold=True)
    h1.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    h1.paragraph_format.space_before = Pt(0)
    h1.paragraph_format.space_after = Pt(6)
    h1.paragraph_format.first_line_indent = Cm(0)
    h1.paragraph_format.page_break_before = False
    h1.paragraph_format.keep_with_next = True

    h2 = doc.styles["Heading 2"]
    style_font(h2, 13, bold=True)
    h2.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
    h2.paragraph_format.space_before = Pt(6)
    h2.paragraph_format.space_after = Pt(3)
    h2.paragraph_format.first_line_indent = Cm(0)
    h2.paragraph_format.keep_with_next = True

    h3 = doc.styles["Heading 3"]
    style_font(h3, 13, bold=True, italic=True)
    h3.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
    h3.paragraph_format.space_before = Pt(6)
    h3.paragraph_format.space_after = Pt(3)
    h3.paragraph_format.first_line_indent = Cm(0)
    h3.paragraph_format.keep_with_next = True

    try:
        cap = doc.styles["Caption"]
    except KeyError:
        cap = doc.styles.add_style("Caption", WD_STYLE_TYPE.PARAGRAPH)
    style_font(cap, 11, bold=True)
    cap.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    cap.paragraph_format.space_before = Pt(6)
    cap.paragraph_format.space_after = Pt(3)
    cap.paragraph_format.first_line_indent = Cm(0)

    for name, size, bold in [("TOC 1", 13, True), ("TOC 2", 12, False), ("TOC 3", 12, False)]:
        try:
            st = doc.styles[name]
        except KeyError:
            try:
                st = doc.styles.add_style(name, WD_STYLE_TYPE.PARAGRAPH)
            except Exception:
                continue
        style_font(st, size, bold=bold)
        st.paragraph_format.first_line_indent = Cm(0)
        st.paragraph_format.space_before = Pt(0)
        st.paragraph_format.space_after = Pt(0)

    # Caption variants: "CaptionHinh" is used for figures only, so that the
    # list of figures can be built from it without pulling in table captions.
    try:
        cap_hinh = doc.styles["CaptionHinh"]
    except KeyError:
        cap_hinh = doc.styles.add_style("CaptionHinh", WD_STYLE_TYPE.PARAGRAPH)
        cap_hinh.base_style = doc.styles["Caption"]
    style_font(cap_hinh, 11, bold=True)
    cap_hinh.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.CENTER
    cap_hinh.paragraph_format.space_before = Pt(6)
    cap_hinh.paragraph_format.space_after = Pt(3)
    cap_hinh.paragraph_format.first_line_indent = Cm(0)
    cap_hinh.paragraph_format.line_spacing = 1.0

    # Heading 4 is used for the 5 required sub-sections of every use case.
    h4 = doc.styles["Heading 4"]
    style_font(h4, 12, bold=True)
    h4.paragraph_format.alignment = WD_ALIGN_PARAGRAPH.LEFT
    h4.paragraph_format.space_before = Pt(6)
    h4.paragraph_format.space_after = Pt(2)
    h4.paragraph_format.first_line_indent = Cm(0)
    h4.paragraph_format.keep_with_next = True


def setup_section(section):
    section.page_width = Mm(210)
    section.page_height = Mm(297)
    section.top_margin = Cm(2.0)
    section.bottom_margin = Cm(2.0)
    section.left_margin = Cm(3.0)
    section.right_margin = Cm(1.5)
    section.header_distance = Cm(1.0)
    section.footer_distance = Cm(1.0)


# ---------------------------------------------------------------------------
# Page numbering / fields
# ---------------------------------------------------------------------------

def set_page_number_format(section, fmt, start=None):
    sectPr = section._sectPr
    pgNumType = sectPr.find(qn("w:pgNumType"))
    if pgNumType is None:
        pgNumType = OxmlElement("w:pgNumType")
        sectPr.insert_element_before(
            pgNumType,
            "w:cols", "w:formProt", "w:vAlign", "w:noEndnote", "w:titlePg",
            "w:textDirection", "w:bidi", "w:rtlGutter", "w:docGrid",
            "w:printerSettings", "w:sectPrChange",
        )
    pgNumType.set(qn("w:fmt"), fmt)
    if start is not None:
        pgNumType.set(qn("w:start"), str(start))


def add_page_number_footer(section, fmt, start=None):
    section.footer.is_linked_to_previous = False
    footer = section.footer
    p = footer.paragraphs[0]
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.first_line_indent = Cm(0)
    for r in list(p.runs):
        r._element.getparent().remove(r._element)
    run = p.add_run()
    f1 = OxmlElement("w:fldChar"); f1.set(qn("w:fldCharType"), "begin")
    it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = "PAGE"
    f2 = OxmlElement("w:fldChar"); f2.set(qn("w:fldCharType"), "separate")
    t = OxmlElement("w:t"); t.text = "1"
    f3 = OxmlElement("w:fldChar"); f3.set(qn("w:fldCharType"), "end")
    run._r.append(f1); run._r.append(it); run._r.append(f2); run._r.append(t); run._r.append(f3)
    set_font(run, 11)
    set_page_number_format(section, fmt, start)


def set_update_fields(doc):
    settings = doc.settings.element
    for el in settings.findall(qn("w:updateFields")):
        settings.remove(el)
    uf = OxmlElement("w:updateFields")
    uf.set(qn("w:val"), "true")
    compat = settings.find(qn("w:compat"))
    if compat is not None:
        compat.addprevious(uf)
    else:
        settings.append(uf)


# ---------------------------------------------------------------------------
# Content helpers
# ---------------------------------------------------------------------------

def add_centered(doc, text, size=13, bold=False, italic=False, space_before=0, space_after=0):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.first_line_indent = Cm(0)
    p.paragraph_format.space_before = Pt(space_before)
    p.paragraph_format.space_after = Pt(space_after)
    r = p.add_run(text)
    set_font(r, size, bold=bold, italic=italic)
    return p


def add_h1(doc, text, break_before=False):
    p = doc.add_paragraph(style="Heading 1")
    if break_before:
        r0 = p.add_run()
        r0.add_break(WD_BREAK.PAGE)
    r = p.add_run(text)
    set_font(r, 14, bold=True)
    return p


def add_h2(doc, text):
    p = doc.add_paragraph(style="Heading 2")
    r = p.add_run(text)
    set_font(r, 13, bold=True)
    return p


def add_h3(doc, text):
    p = doc.add_paragraph(style="Heading 3")
    r = p.add_run(text)
    set_font(r, 13, bold=True, italic=True)
    return p


def add_body(doc, text, indent=True):
    p = doc.add_paragraph(style="Normal")
    p.paragraph_format.first_line_indent = Cm(1.0) if indent else Cm(0)
    r = p.add_run(text)
    set_font(r, 13)
    return p


def add_bold_body(doc, text):
    p = doc.add_paragraph(style="Normal")
    p.paragraph_format.first_line_indent = Cm(0)
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(3)
    p.paragraph_format.keep_with_next = True
    r = p.add_run(text)
    set_font(r, 13, bold=True)
    return p


def add_bullet(doc, text):
    p = doc.add_paragraph(style="Normal")
    p.paragraph_format.left_indent = Cm(1.5)
    p.paragraph_format.first_line_indent = Cm(-0.5)
    p.paragraph_format.space_after = Pt(0)
    r = p.add_run("– " + text)
    set_font(r, 13)
    return p


def add_note(doc, text):
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    p.paragraph_format.space_before = Pt(3)
    p.paragraph_format.space_after = Pt(3)
    r = p.add_run(text)
    set_font(r, 11, italic=True, color=GRAY)
    return p


def add_caption(doc, text, style="Caption"):
    p = doc.add_paragraph(style=style)
    r = p.add_run(text)
    set_font(r, 11, bold=True)
    return p


def shade_cell(cell, fill):
    tcPr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    tcPr.append(shd)


def add_table(doc, headers, rows, caption=None, widths=None):
    if caption:
        add_caption(doc, caption)
    table = doc.add_table(rows=1, cols=len(headers))
    table.style = "Table Grid"
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, h in enumerate(headers):
        cell = table.rows[0].cells[i]
        cell.text = ""
        p = cell.paragraphs[0]
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.first_line_indent = Cm(0)
        p.paragraph_format.line_spacing = 1.0
        r = p.add_run(h)
        set_font(r, 12, bold=True)
        shade_cell(cell, "D9D9D9")
    for row in rows:
        cells = table.add_row().cells
        for i, val in enumerate(row):
            cells[i].text = ""
            p = cells[i].paragraphs[0]
            p.alignment = WD_ALIGN_PARAGRAPH.LEFT
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.line_spacing = 1.0
            r = p.add_run(str(val))
            set_font(r, 12)
    if widths:
        for i, w in enumerate(widths):
            for row in table.rows:
                row.cells[i].width = Cm(w)
    return table


def add_signature_table(doc, left, right):
    table = doc.add_table(rows=1, cols=2)
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    for i, text in enumerate([left, right]):
        cell = table.rows[0].cells[i]
        cell.text = ""
        p = cell.paragraphs[0]
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.first_line_indent = Cm(0)
        r = p.add_run(text)
        set_font(r, 12)
    return table


def add_toc(doc):
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    r = p.add_run()
    f1 = OxmlElement("w:fldChar"); f1.set(qn("w:fldCharType"), "begin")
    it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve"); it.text = 'TOC \\o "1-3" \\h \\z \\u'
    f2 = OxmlElement("w:fldChar"); f2.set(qn("w:fldCharType"), "separate")
    t = OxmlElement("w:t"); t.text = "Nhấp chuột phải > Update Field để cập nhật mục lục."
    f3 = OxmlElement("w:fldChar"); f3.set(qn("w:fldCharType"), "end")
    r._r.append(f1); r._r.append(it); r._r.append(f2); r._r.append(t); r._r.append(f3)
    set_font(r, 13)
    return p


def add_style_toc(doc, style_name, placeholder):
    """TOC field built from a paragraph style (used for the figure/table lists)."""
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    r = p.add_run()
    f1 = OxmlElement("w:fldChar"); f1.set(qn("w:fldCharType"), "begin")
    it = OxmlElement("w:instrText"); it.set(qn("xml:space"), "preserve")
    it.text = 'TOC \\h \\z \\t "%s,1"' % style_name
    f2 = OxmlElement("w:fldChar"); f2.set(qn("w:fldCharType"), "separate")
    t = OxmlElement("w:t"); t.text = placeholder
    f3 = OxmlElement("w:fldChar"); f3.set(qn("w:fldCharType"), "end")
    r._r.append(f1); r._r.append(it); r._r.append(f2); r._r.append(t); r._r.append(f3)
    set_font(r, 12)
    return p


def add_figure(doc, image_path, caption, width_cm=16.0):
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    p.paragraph_format.first_line_indent = Cm(0)
    p.paragraph_format.space_before = Pt(6)
    p.paragraph_format.space_after = Pt(6)
    if image_path and os.path.exists(image_path):
        shape = p.add_run().add_picture(str(image_path), width=Cm(width_cm))
        docPr = shape._inline.docPr
        docPr.set("descr", caption)
        docPr.set("title", caption[:120])
    else:
        label = "[Chờ chèn ảnh]" if not image_path else "[Chưa có hình: %s]" % image_path
        r = p.add_run(label)
        set_font(r, 12, italic=True, color=GRAY)
    add_caption(doc, caption, style="CaptionHinh")


def add_figure_placeholder(doc, caption):
    add_figure(doc, None, caption)


# ---------------------------------------------------------------------------
# Front matter
# ---------------------------------------------------------------------------

def add_cover(doc):
    add_centered(doc, "BỘ GIÁO DỤC VÀ ĐÀO TẠO", 13, bold=True, space_before=24)
    add_centered(doc, "TRƯỜNG ĐẠI HỌC XÂY DỰNG HÀ NỘI", 14, bold=True)
    add_centered(doc, "KHOA …", 13, bold=True)
    add_centered(doc, "", 12, space_before=18)
    add_centered(doc, "ĐỒ ÁN TỐT NGHIỆP", 18, bold=True)
    add_centered(doc, "", 12, space_before=18)
    add_centered(doc, "Đề tài: Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến", 14, bold=True)
    add_centered(doc, "", 12, space_before=24)
    add_centered(doc, "Sinh viên: [Họ và tên]", 13)
    add_centered(doc, "Mã SV: [......]    Lớp: [......]", 13)
    add_centered(doc, "Khóa: [......]    Ngành: [......]", 13)
    add_centered(doc, "Giảng viên hướng dẫn: [......]", 13)
    add_centered(doc, "", 12, space_before=48)
    add_centered(doc, "Hà Nội, tháng 11 năm 2026", 13, italic=True)
    add_note(doc, "Mẫu báo cáo — thay [...] bằng thông tin thực tế. Có thể chèn logo Trường tại vị trí này.")


def add_comment_page(doc, title, role, break_before=False):
    add_h1(doc, title, break_before=break_before)
    add_body(doc, "Nội dung nhận xét (dán bản nhận xét hoặc ghi trực tiếp):", indent=False)
    add_note(doc, "Trang này dùng để dán bản nhận xét của " + role.lower() + " hoặc thay bằng bản nhận xét có chữ ký.")
    for _ in range(5):
        p = doc.add_paragraph()
        p.paragraph_format.first_line_indent = Cm(0)
        p.paragraph_format.space_after = Pt(12)
    add_signature_table(doc, role + "\n(Ký, ghi rõ họ tên)", "Ngày … tháng … năm …")


def add_abstract(doc):
    add_h1(doc, "TÓM TẮT", break_before=True)
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    r = p.add_run("Tên đề tài: Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến")
    set_font(r, 13, bold=True)
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    r = p.add_run("Sinh viên thực hiện: [Họ và tên]    Mã SV: [......]    Lớp: [......]")
    set_font(r, 13)
    add_body(doc,
        "Trong bối cảnh nhu cầu giải trí và sự kiện ngày càng tăng, bán vé trực tuyến trở thành "
        "một phần quan trọng của hoạt động tổ chức sự kiện. Các hệ thống vé truyền thống thường "
        "gặp hạn chế về quản lý sơ đồ ghế, chống đặt trùng, thanh toán và kiểm soát vé tại cổng. "
        "Đồ án xây dựng hệ thống quản lý bán vé sự kiện trực tuyến theo kiến trúc modular monolith, "
        "sử dụng ASP.NET Core, React và PostgreSQL. Hệ thống hỗ trợ quản lý sự kiện, suất diễn, hạng vé; "
        "giữ chỗ và đặt hàng; thanh toán trực tuyến qua PayPal; phát hành vé điện tử với mã QR ký số; "
        "check-in tại cổng theo thời gian thực và hỗ trợ chế độ ngoại tuyến; và gửi thông báo đa kênh. "
        "Kết quả đạt được là một hệ thống hoàn chỉnh ở phạm vi MVP, "
        "có khả năng mở rộng, bảo mật và dễ triển khai, đáp ứng các yêu cầu chức năng và phi chức năng đã đề ra. "
        "Đồ án cũng đưa ra hướng phát triển như ứng dụng di động, phân tích dữ liệu và mở rộng phương thức thanh toán.")
    add_body(doc,
        "Báo cáo được tổ chức thành bốn chương. Chương I trình bày lý do, mục tiêu, đối tượng, phạm vi "
        "và phương pháp nghiên cứu. Chương II giới thiệu cơ sở lý thuyết, công nghệ sử dụng và phân tích "
        "yêu cầu chức năng, phi chức năng của hệ thống. Chương III trình bày thiết kế kiến trúc, cơ sở dữ liệu, "
        "API, giao diện, bảo mật, kiểm thử và triển khai. Chương IV đặc tả chi tiết 24 use case cốt lõi thuộc "
        "chín nhóm chức năng. Phần kết luận tóm tắt kết quả, hạn chế và hướng phát triển.")
    p = doc.add_paragraph()
    p.paragraph_format.first_line_indent = Cm(0)
    r = p.add_run("Từ khóa: bán vé trực tuyến, đặt vé sự kiện, ASP.NET Core, React, PostgreSQL, QR code, check-in.")
    set_font(r, 13, bold=True)


def add_task_page(doc):
    add_h1(doc, "NHIỆM VỤ ĐỒ ÁN TỐT NGHIỆP", break_before=True)
    add_table(doc,
        ["Thông tin", "Nội dung", "Thông tin", "Nội dung"],
        [
            ["Họ và tên sinh viên", "[......]", "Mã SV", "[......]"],
            ["Lớp", "[......]", "Khóa", "[......]"],
            ["Ngành/Chuyên ngành", "[......]", "Hệ đào tạo", "[......]"],
            ["Khoa", "[......]", "Nhóm chuyên môn", "[......]"],
            ["GV hướng dẫn", "[......]", "Email/ĐT", "[......]"],
            ["Thời gian thực hiện", "[......]", "Đợt ĐATN", "[......]"],
        ],
        caption="Bảng 1. Thông tin chung của đồ án",
        widths=[3.2, 4.0, 3.2, 4.0],
    )
    add_bold_body(doc, "Mục tiêu và yêu cầu của ĐATN")
    add_body(doc, "Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến hoàn chỉnh, đáp ứng các yêu cầu chức năng "
                  "và phi chức năng đã được phân tích; có khả năng triển khai, bảo trì và mở rộng.")
    add_bold_body(doc, "Phạm vi, nội dung công việc và sản phẩm cần nộp")
    add_body(doc, "Phạm vi: hệ thống bán vé cho sự kiện offline, bao gồm cả chỗ ngồi thường (GA) và chỗ ngồi có ghế (reserved seating). "
                  "Sản phẩm: báo cáo thuyết minh, mã nguồn, cơ sở dữ liệu, tài liệu hướng dẫn cài đặt và các minh chứng kiểm thử.")
    add_bold_body(doc, "Kế hoạch/mốc tiến độ dự kiến")
    add_table(doc,
        ["STT", "Kế hoạch", "Thời gian (mốc)", "Ghi chú"],
        [
            ["1", "Phân tích yêu cầu, khảo sát", "Tuần 1–3", "Hoàn thành M1"],
            ["2", "Thiết kế kiến trúc, CSDL, API", "Tuần 4–6", "Hoàn thành M2"],
            ["3", "Triển khai backend và frontend", "Tuần 7–12", "Bản chạy được"],
            ["4", "Kiểm thử, viết báo cáo", "Tuần 13–15", "Hoàn thành M3"],
        ],
        caption="Bảng 2. Kế hoạch tiến độ dự kiến",
        widths=[1.2, 6.0, 3.5, 3.5],
    )
    add_signature_table(doc, "Sinh viên thực hiện\n(Ký, ghi rõ họ tên)", "Giảng viên hướng dẫn\n(Ký, ghi rõ họ tên)")


def add_preface(doc):
    add_h1(doc, "LỜI NÓI ĐẦU", break_before=True)
    add_bold_body(doc, "Lý do chọn đề tài")
    add_body(doc,
        "Nhu cầu tổ chức sự kiện, biểu diễn, thi đấu và hội chợ ngày càng tăng, kéo theo nhu cầu bán vé "
        "nhanh, chính xác và thuận tiện. Phương thức bán vé thủ công hoặc bán vé giấy dễ gây quá tải, khó "
        "kiểm soát số lượng, dễ làm giả và khó đối soát doanh thu. Sinh viên chọn đề tài nhằm xây dựng một "
        "hệ thống bán vé trực tuyến có khả năng quản lý tập trung, chống đặt trùng và hỗ trợ kiểm soát vé tại cổng.")
    add_body(doc,
        "Đồ án cũng là cơ hội vận dụng các kiến thức đã học về lập trình hướng đối tượng, cơ sở dữ liệu, kiến trúc "
        "phần mềm, an toàn thông tin và phát triển ứng dụng web. Thông qua quá trình phân tích, thiết kế và triển khai, "
        "sinh viên rèn luyện kỹ năng làm việc theo nhóm, quản lý mã nguồn và kiểm thử phần mềm.")
    add_bold_body(doc, "Mục tiêu")
    add_body(doc, "Mục tiêu tổng quát của đồ án là xây dựng một hệ thống quản lý bán vé sự kiện trực tuyến hoàn chỉnh, "
                  "từ khâu khai thác sự kiện, giữ chỗ, thanh toán đến phát hành vé và check-in. Các mục tiêu cụ thể gồm:")
    for t in [
        "Phân tích yêu cầu chức năng, phi chức năng và xây dựng mô hình nghiệp vụ.",
        "Thiết kế kiến trúc modular monolith, cơ sở dữ liệu quan hệ và API REST.",
        "Triển khai 10 module nghiệp vụ Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission, Media và Notification.",
        "Bảo đảm an toàn thông tin, hiệu năng và khả năng mở rộng.",
        "Kiểm thử, đánh giá và xây dựng tài liệu hướng dẫn triển khai.",
    ]:
        add_bullet(doc, t)
    add_bold_body(doc, "Đối tượng và phạm vi")
    add_body(doc, "Đối tượng nghiên cứu là hệ thống bán vé cho sự kiện offline, bao gồm cả chỗ ngồi thường (GA) và "
                  "chỗ ngồi có ghế (reserved seating). Phạm vi đồ án tập trung vào các chức năng cốt lõi: quản lý sự kiện, "
                  "suất diễn, hạng vé; giữ chỗ; đặt hàng; thanh toán; phát hành vé; check-in; thông báo; quản trị và phân quyền.")
    for t in [
        "Không bao gồm các dịch vụ vận chuyển, lưu trú, nhà hàng hoặc tổ chức tour.",
        "Không tích hợp cổng thanh toán tiền mặt tại quầy trong phạm vi đồ án.",
        "Không sử dụng camera AI để nhận diện người dùng tại cổng.",
        "Dữ liệu trong đồ án là dữ liệu mẫu, không phải dữ liệu production.",
    ]:
        add_bullet(doc, t)
    add_bold_body(doc, "Phương pháp thực hiện")
    for t in [
        "Nghiên cứu tài liệu, khảo sát các hệ thống bán vé hiện có và so sánh công nghệ.",
        "Phân tích yêu cầu bằng use case, xây dựng mô hình nghiệp vụ và cơ sở dữ liệu.",
        "Thiết kế kiến trúc, API và giao diện; triển khai theo từng vòng lặp (iterative).",
        "Kiểm thử đơn vị, tích hợp, tải và bảo mật; đánh giá kết quả theo mục tiêu đã đặt ra.",
    ]:
        add_bullet(doc, t)
    add_bold_body(doc, "Bố cục báo cáo")
    add_body(doc,
        "Báo cáo gồm bốn chương. Chương I trình bày lý do, mục tiêu, đối tượng, phạm vi và phương pháp nghiên cứu. "
        "Chương II trình bày cơ sở lý thuyết, công nghệ sử dụng và phân tích yêu cầu hệ thống. Chương III trình bày "
        "thiết kế và triển khai hệ thống. Chương IV đặc tả chi tiết các use case cốt lõi của hệ thống. "
        "Phần kết luận tóm tắt kết quả, hạn chế và hướng phát triển; phần phụ lục "
        "cung cấp tài liệu tham khảo và hướng dẫn cài đặt.")
    add_bold_body(doc, "Lời cảm ơn")
    add_body(doc,
        "Em xin gửi lời cảm ơn chân thành đến giảng viên hướng dẫn, các thầy cô Khoa Công nghệ thông tin và các bạn "
        "đã hỗ trợ em trong quá trình thực hiện đồ án. Do kiến thức và thời gian còn hạn chế, báo cáo không tránh khỏi "
        "thiếu sót; em rất mong nhận được ý kiến đóng góp của thầy cô và các bạn để đồ án được hoàn thiện hơn.")


def add_declaration(doc):
    add_h1(doc, "CAM ĐOAN", break_before=True)
    add_body(doc,
        "Tôi tên là: [Họ và tên], sinh viên lớp [......], mã sinh viên [......], khóa [......], ngành [......], "
        "Trường Đại học Xây dựng Hà Nội.")
    add_body(doc,
        "Tôi xin cam đoan đồ án tốt nghiệp “Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến” là công trình "
        "nghiên cứu và thực hiện của riêng tôi dưới sự hướng dẫn của [tên giảng viên hướng dẫn]. Các kết quả, số liệu "
        "và nội dung trong báo cáo là trung thực, không sao chép từ bất kỳ công trình nào khác; mọi tài liệu tham khảo "
        "đều được trích dẫn đầy đủ và đúng quy định.")
    add_body(doc,
        "Tôi xin chịu hoàn toàn trách nhiệm về nội dung và các vi phạm (nếu có) liên quan đến liêm chính học thuật, "
        "sở hữu trí tuệ và bảo mật thông tin trong quá trình thực hiện đồ án.")
    add_signature_table(doc, "Sinh viên thực hiện\n(Ký, ghi rõ họ tên)", "Ngày … tháng … năm …")


def add_toc_page(doc):
    add_h1(doc, "MỤC LỤC", break_before=True)
    add_toc(doc)
    add_note(doc, "Ghi chú: nhấp chuột phải vào mục lục > Update Field để cập nhật số trang sau khi chỉnh sửa nội dung.")

    add_h1(doc, "DANH MỤC HÌNH", break_before=True)
    add_style_toc(doc, "CaptionHinh", "Nhấp chuột phải > Update Field để cập nhật danh mục hình.")
    add_note(doc, "Danh mục hình được sinh tự động từ các đoạn chú thích dạng “Hình 4.N” trong báo cáo.")

    add_h1(doc, "DANH MỤC BẢNG", break_before=True)
    add_style_toc(doc, "Caption", "Nhấp chuột phải > Update Field để cập nhật danh mục bảng.")
    add_note(doc, "Danh mục bảng được sinh tự động từ các đoạn chú thích dạng “Bảng 4.N” trong báo cáo.")


# ---------------------------------------------------------------------------
# Chapters
# ---------------------------------------------------------------------------

def add_chapter1(doc):
    add_h1(doc, "CHƯƠNG I. MỞ ĐẦU")
    add_h2(doc, "1.1. Lý do chọn đề tài")
    add_body(doc,
        "Trong những năm gần đây, các hoạt động văn hóa, nghệ thuật, thể thao và giải trí phát triển mạnh, kéo theo "
        "nhu cầu bán vé số lượng lớn trong thời gian ngắn. Các hình thức bán vé truyền thống như vé giấy, bán tại quầy "
        "hoặc gọi điện đặt vé thường gây ra tình trạng ùn tắc, khó kiểm soát số lượng và dễ xảy ra sai sót. Vé giấy cũng "
        "khó chống làm giả và khó đối soát với doanh thu thực tế.")
    add_body(doc,
        "Việc xây dựng một hệ thống bán vé trực tuyến giúp tổ chức sự kiện quản lý tập trung từ danh mục sự kiện, suất diễn, "
        "hạng vé, sơ đồ ghế, tồn kho, đơn hàng, thanh toán cho đến phát hành vé và kiểm soát tại cổng. Hệ thống cũng giúp "
        "khách hàng tra cứu, chọn chỗ, thanh toán và nhận vé thuận tiện, đồng thời giảm tải cho nhân sự vận hành.")
    add_body(doc,
        "Xuất phát từ nhu cầu thực tiễn và mong muốn vận dụng kiến thức đã học, sinh viên lựa chọn đề tài “Xây dựng hệ thống "
        "quản lý bán vé sự kiện trực tuyến” làm đồ án tốt nghiệp. Đề tài tập trung vào các bài toán cốt lõi: chống đặt trùng, "
        "bảo đảm toàn vẹn dữ liệu, thanh toán an toàn và kiểm soát vé tại cổng.")

    add_h2(doc, "1.2. Mục tiêu nghiên cứu")
    add_h3(doc, "1.2.1. Mục tiêu tổng quát")
    add_body(doc,
        "Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến hoàn chỉnh, có khả năng đáp ứng các nhu cầu cơ bản của "
        "đơn vị tổ chức và khách hàng, bảo đảm tính đúng đắn của dữ liệu, an toàn thông tin và khả năng mở rộng.")
    add_h3(doc, "1.2.2. Mục tiêu cụ thể")
    for t in [
        "Phân tích yêu cầu chức năng, phi chức năng và xây dựng mô hình nghiệp vụ cho hệ thống bán vé.",
        "Thiết kế kiến trúc modular monolith, cơ sở dữ liệu quan hệ và API REST.",
        "Triển khai 10 module nghiệp vụ: Identity, Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission, Media và Notification.",
        "Áp dụng các biện pháp bảo mật: xác thực OIDC, phân quyền RBAC, CSRF, rate limit và audit log.",
        "Kiểm thử hệ thống và xây dựng tài liệu hướng dẫn cài đặt, vận hành.",
    ]:
        add_bullet(doc, t)

    add_h2(doc, "1.3. Đối tượng và phạm vi nghiên cứu")
    add_body(doc,
        "Đối tượng nghiên cứu là hệ thống bán vé cho sự kiện offline, bao gồm chỗ ngồi thường (GA) và chỗ ngồi có ghế "
        "(reserved seating). Hệ thống phục vụ năm nhóm vai trò: khách hàng, người mua vé, ban tổ chức, nhân viên soát vé và "
        "quản trị viên; trong đó khách hàng có thể khám phá sự kiện trước khi đăng nhập.")
    for t in [
        "Phạm vi chức năng: quản lý sự kiện, suất diễn, hạng vé; giữ chỗ; đặt hàng; thanh toán; phát hành vé; check-in; thông báo; quản trị.",
        "Phạm vi dữ liệu: sử dụng dữ liệu mẫu do đồ án tự tạo; không kết nối hệ thống thật của doanh nghiệp.",
        "Không bao gồm: vận chuyển, lưu trú, nhà hàng, tổ chức tour, thanh toán tiền mặt tại quầy và nhận diện camera AI.",
    ]:
        add_bullet(doc, t)

    add_h2(doc, "1.4. Phương pháp nghiên cứu")
    add_body(doc,
        "Đồ án được thực hiện theo phương pháp nghiên cứu hệ thống và phát triển phần mềm lặp. Các bước chính gồm: khảo sát "
        "và phân tích yêu cầu; thiết kế kiến trúc, cơ sở dữ liệu và giao diện; triển khai; kiểm thử; đánh giá và hoàn thiện.")
    for t in [
        "Phương pháp phân tích: thu thập yêu cầu, xây dựng use case, luồng nghiệp vụ và mô hình dữ liệu.",
        "Phương pháp thiết kế: thiết kế kiến trúc module, cơ sở dữ liệu quan hệ, API REST và giao diện người dùng.",
        "Phương pháp triển khai: lập trình backend bằng ASP.NET Core, frontend bằng React, lưu trữ PostgreSQL.",
        "Phương pháp kiểm thử: unit test, integration test, load test và security test.",
    ]:
        add_bullet(doc, t)

    add_h2(doc, "1.5. Bố cục báo cáo")
    add_body(doc,
        "Ngoài phần mở đầu, kết luận, tài liệu tham khảo và phụ lục, báo cáo gồm bốn chương. Chương I trình bày lý do, mục tiêu, "
        "đối tượng, phạm vi và phương pháp nghiên cứu. Chương II trình bày cơ sở lý thuyết, công nghệ sử dụng và phân tích yêu cầu "
        "hệ thống. Chương III trình bày thiết kế kiến trúc, cơ sở dữ liệu, API, giao diện, bảo mật, kiểm thử và triển khai. "
        "Chương IV đặc tả chi tiết các use case cốt lõi thuộc các nhóm chức năng của hệ thống.")


def add_chapter2(doc):
    add_h1(doc, "CHƯƠNG II. CƠ SỞ LÝ THUYẾT VÀ PHÂN TÍCH YÊU CẦU", break_before=True)
    add_h2(doc, "2.1. Tổng quan về hệ thống bán vé trực tuyến")
    add_h3(doc, "2.1.1. Khái niệm và mô hình hoạt động")
    add_body(doc,
        "Hệ thống bán vé trực tuyến là hệ thống cho phép khách hàng tra cứu sự kiện, chọn suất diễn, chọn chỗ hoặc loại vé, "
        "giữ chỗ tạm thời, thanh toán trực tuyến và nhận vé điện tử. Về phía ban tổ chức, hệ thống cung cấp công cụ quản lý "
        "sự kiện, suất diễn, hạng vé, sơ đồ ghế, tồn kho, đơn hàng, doanh thu và danh sách check-in.")
    add_body(doc,
        "Mô hình hoạt động của hệ thống có thể chia thành bốn giai đoạn: (1) ban tổ chức tạo và công bố sự kiện; (2) khách "
        "hàng chọn vé và giữ chỗ; (3) khách hàng thanh toán và hệ thống phát hành vé; (4) khách hàng sử dụng vé để check-in "
        "tại cổng. Mỗi giai đoạn đều có ràng buộc dữ liệu và kiểm soát truy cập riêng.")
    add_h3(doc, "2.1.2. Các thành phần chính")
    for t in [
        "Quản lý danh mục: sự kiện, địa điểm, suất diễn, hạng vé và danh mục phân loại.",
        "Quản lý sơ đồ và tồn kho: sơ đồ ghế, khu vực GA, ghế cụ thể, sức chứa và trạng thái.",
        "Giữ chỗ và đặt hàng: giỏ vé, giữ chỗ tạm thời, chuyển thành đơn hàng.",
        "Thanh toán: tạo giao dịch, xác minh kết quả, xử lý hoàn tiền và đối soát.",
        "Vé và check-in: phát hành vé, ký QR, kiểm tra vé, ghi nhận check-in và xử lý offline.",
        "Thông báo: email, SMS, push notification và thông báo trong ứng dụng.",
        "Quản trị: người dùng, vai trò, quyền, tổ chức và nhật ký hệ thống.",
    ]:
        add_bullet(doc, t)

    add_h2(doc, "2.2. Công nghệ sử dụng")
    add_body(doc,
        "Hệ thống được xây dựng theo kiến trúc modular monolith, sử dụng các công nghệ mã nguồn mở và phổ biến, dễ triển khai, "
        "dễ bảo trì và có cộng đồng hỗ trợ lớn. Bảng dưới đây tóm tắt các công nghệ chính.")
    add_table(doc,
        ["Công nghệ", "Phiên bản", "Vai trò"],
        [
            ["ASP.NET Core", "10.0", "Backend, API REST, middleware, background worker"],
            ["Entity Framework Core", "10.0.13", "ORM, migration, truy vấn PostgreSQL"],
            ["Npgsql", "10.0.3", "EF Core provider cho PostgreSQL"],
            ["PostgreSQL", "16", "Cơ sở dữ liệu quan hệ chính"],
            ["React / React DOM", "18.3", "Frontend SPA"],
            ["TypeScript", "5.6", "Ngôn ngữ lập trình frontend"],
            ["Vite", "5.4", "Build tool và dev server"],
            ["Tailwind CSS", "3.4", "Utility-first CSS"],
            ["Konva / react-konva", "9.3 / 18.2", "Hiển thị sơ đồ ghế tương tác"],
            ["SignalR", "8.0", "Cập nhật tồn kho realtime"],
            ["RabbitMQ", "4.3", "Message broker cho một số tích hợp"],
            ["Redis", "7.4", "Cache"],
            ["OpenIddict", "7.7.2", "OAuth 2.0 / OpenID Connect authorization server"],
            ["Serilog", "10.0", "Structured logging"],
            ["Docker Compose", "2.x", "Đóng gói và triển khai hạ tầng"],
        ],
        caption="Bảng 2.1. Công nghệ chính sử dụng trong đồ án",
        widths=[3.5, 2.5, 8.0],
    )
    add_h3(doc, "2.2.1. Backend")
    add_body(doc,
        "Backend được xây dựng bằng ASP.NET Core theo kiến trúc modular monolith, gồm 10 module nghiệp vụ: Identity, "
        "Catalog, MapDefinition, Inventory, Booking, Payment, Ticketing, Admission, Media và Notification. Bên cạnh đó là "
        "Ticketing.Api (composition root), Ticketing.Core (contract và DTO dùng chung), Ticketing.Infrastructure (unit of work, "
        "outbox/inbox, middleware) và TicketIssuance.Worker (host riêng cho việc phát hành vé). Mỗi module có DbContext riêng, "
        "domain model, application service và API endpoint; hệ thống hiện có 11 DbContext với 67 DbSet.")
    add_body(doc,
        "Cơ chế outbox/inbox bảo đảm tính nhất quán giữa các module. Outbox dispatcher chạy trong tiến trình backend; RabbitMQ "
        "được dùng cho một số tích hợp riêng (thông báo, media, một số sự kiện nội bộ) chứ không phải là đường đi bắt buộc của "
        "mọi sự kiện.")
    add_h3(doc, "2.2.2. Frontend")
    add_body(doc,
        "Frontend là ứng dụng React 18 + TypeScript, sử dụng Vite làm build tool, React Router cho điều hướng, Tailwind CSS cho "
        "giao diện và Konva/react-konva để hiển thị sơ đồ ghế. Một số thư viện hỗ trợ khác gồm TipTap (soạn thảo nội dung), "
        "qrcode.react (sinh mã QR), @zxing/browser (quét QR phía client) và @microsoft/signalr (cập nhật tồn kho realtime). "
        "Ứng dụng giao tiếp với backend qua API REST cùng cơ chế phiên BFF; khi đóng gói production, frontend được phục vụ bởi Nginx.")
    add_body(doc,
        "Ngoài SPA, dự án còn có một ứng dụng Android dạng WebView dùng cho việc quét vé tại cổng (production/android-scanner).")
    add_h3(doc, "2.2.3. Hạ tầng")
    add_body(doc,
        "Hệ thống được đóng gói bằng Docker Compose, gồm PostgreSQL 16, RabbitMQ 4.3, Redis 7.4, MinIO, OpenTelemetry Collector, "
        "Prometheus, Alertmanager, backend, worker phát hành vé và frontend. Mỗi thành phần có health check, cấu hình qua biến môi "
        "trường và chỉ bind vào loopback của máy chủ. Các cổng mặc định: frontend 3000, backend 5000, PostgreSQL 5433. "
        "Migration được quản lý bằng EF Core và chạy riêng trước khi khởi động backend.")
    add_note(doc,
        "Nguồn: production/docker-compose.yml, production/backend/Dockerfile, production/frontend/Dockerfile.")

    add_h2(doc, "2.3. Phân tích yêu cầu chức năng")
    add_body(doc,
        "Yêu cầu chức năng được xác định bằng cách rà soát toàn bộ mã nguồn backend: trích 231 route riêng biệt bằng Roslyn, "
        "sau đó gộp thành 284 use case thuộc 28 nhóm chức năng. Năm nhóm actor nghiệp vụ gồm Khách, Người mua vé, Ban tổ chức, "
        "Nhân viên soát vé và Quản trị viên; ngoài ra còn các actor hỗ trợ như PayPal, VNPAY (chỉ khi bật cấu hình), Brevo, FCM, "
        "MinIO và hệ thống giám sát. Bảng 2.2 tóm tắt 28 nhóm chức năng.")
    add_table(doc,
        ["Nhóm", "Chức năng", "Số use case", "Actor chính"],
        [
            ["01", "Đăng ký, đăng nhập và khôi phục tài khoản", "8", "Khách"],
            ["02", "Quản lý hồ sơ, MFA và phiên đăng nhập", "14", "Người dùng"],
            ["03", "Quản trị tài khoản người dùng", "11", "Quản trị viên"],
            ["04", "Quản trị vai trò và quyền", "15", "Quản trị viên"],
            ["05", "Quản lý tổ chức", "7", "Quản trị viên"],
            ["06", "Quản lý thành viên và quyền tổ chức", "15", "Ban tổ chức"],
            ["07", "Khám phá sự kiện và chọn vé", "10", "Khách"],
            ["08", "Quản lý và duyệt sự kiện", "11", "Ban tổ chức"],
            ["09", "Quản lý địa điểm và sơ đồ ghế", "7", "Ban tổ chức"],
            ["10", "Quản lý suất diễn và hạng vé", "6", "Ban tổ chức"],
            ["11", "Giữ chỗ và đặt đơn mua vé", "10", "Người mua vé"],
            ["12", "Thanh toán và xác nhận từ cổng", "6", "Người mua vé"],
            ["13", "Xem và phát hành vé QR", "2", "Người mua vé"],
            ["14", "Vận hành cổng và phân công soát vé", "9", "Ban tổ chức"],
            ["15", "Soát vé trực tuyến, ngoại tuyến và Android", "11", "Nhân viên soát vé"],
            ["16", "Vận hành đơn hàng và phát hành thủ công", "5", "Ban tổ chức"],
            ["17", "Theo dõi bán vé, báo cáo và người tham dự", "9", "Ban tổ chức"],
            ["18", "Đối soát thanh toán, ngoại lệ và hoàn tiền", "5", "Quản trị viên"],
            ["19", "Quản lý chính sách phí", "7", "Quản trị viên"],
            ["20", "Đối soát và ghi nhận chi trả", "9", "Quản trị viên"],
            ["21", "Quản lý, tải lên và sử dụng media", "15", "Ban tổ chức"],
            ["22", "Quản lý thông báo cá nhân và thiết bị", "11", "Người dùng"],
            ["23", "Quản lý template và phiên bản thông báo", "8", "Quản trị viên"],
            ["24", "Cấu hình, tạo và lên lịch thông báo", "9", "Ban tổ chức"],
            ["25", "Giám sát, audit và vận hành hàng chờ", "12", "Quản trị viên"],
            ["26", "Xử lý tự động theo thời gian và sự kiện", "25", "Hệ thống"],
            ["27", "Tích hợp máy và chức năng hỗ trợ / thử nghiệm", "11", "Hệ thống"],
            ["28", "Tự động thông báo và xử lý media", "16", "Hệ thống"],
        ],
        caption="Bảng 2.2. Danh sách 28 nhóm use case",
        widths=[1.2, 8.0, 2.3, 2.5],
    )
    add_note(doc,
        "Nguồn: docs/diagrams/usecase/README.md, TRACEABILITY.md và ENDPOINT-COVERAGE.csv. Chi tiết 284 use case không in "
        "trong báo cáo; có thể tra theo mã UC trong phụ lục.")
    add_body(doc,
        "Luồng đặt vé điển hình: khách hàng chọn sự kiện → chọn suất diễn → chọn ghế hoặc loại vé GA → hệ thống giữ chỗ trong "
        "khoảng thời gian giới hạn → khách hàng thanh toán → hệ thống xác minh và phát hành vé → khách hàng nhận vé qua email/ứng dụng "
        "→ check-in tại cổng.")

    add_h2(doc, "2.4. Phân tích yêu cầu phi chức năng")
    add_body(doc,
        "Yêu cầu phi chức năng được xây dựng theo nguyên tắc: mỗi yêu cầu phải có chỉ số đo, mục tiêu, phạm vi đo và cách kiểm "
        "chứng. Các giá trị dưới đây là mục tiêu thiết kế (baseline), chưa phải cam kết SLA thương mại và chưa được đo trên "
        "môi trường production.")
    add_table(doc,
        ["Mã", "Yêu cầu", "Mục tiêu thiết kế"],
        [
            ["NFR-01", "Hiệu năng", "p95: public catalog 250 ms; event/map 400 ms; create hold 500 ms; create order 700 ms; check-in 300 ms"],
            ["NFR-02", "Khả dụng", "99,9% mỗi tháng cho booking API trong cửa sổ bán đã công bố"],
            ["NFR-03", "Nhất quán", "Không để xảy ra overbooking; read model trễ tối đa 2 giây (10 giây khi suy giảm)"],
            ["NFR-04", "Bảo mật", "TLS khi truyền; MFA cho vai trò đặc quyền; RBAC + scope tổ chức; CSRF; rate limit; audit"],
            ["NFR-05", "Khả mở rộng", "API stateless; phân vùng theo showId; outbox backlog có thời gian rút ngắn mục tiêu"],
            ["NFR-06", "Phục hồi", "RPO ≤ 5 phút; RTO booking core ≤ 60 phút; RTO public catalog ≤ 30 phút"],
            ["NFR-07", "Quan sát", "100% request có correlation/trace ID; RED metrics cho API; alert gắn với runbook"],
            ["NFR-08", "Khả bảo trì", "Migration tự động; kiểm tra tương thích API; MTTR sau deploy lỗi ≤ 30 phút"],
        ],
        caption="Bảng 2.3. Yêu cầu phi chức năng",
        widths=[1.5, 2.8, 9.7],
    )
    add_note(doc, "Nguồn: docs/requirements/non-functional.md.")

    add_h2(doc, "2.5. Mô hình nghiệp vụ và use case")
    add_body(doc,
        "Mô hình nghiệp vụ xoay quanh các đối tượng chính: sự kiện (Event), địa điểm (Venue), suất diễn (Show), hạng vé "
        "(TicketType), đơn hàng (Order) và vé (Ticket). Mỗi sự kiện có nhiều suất diễn; mỗi suất diễn có nhiều hạng vé; mỗi "
        "đơn hàng chứa nhiều dòng vé; mỗi dòng vé tương ứng với một hoặc nhiều vé sau khi thanh toán.")
    add_body(doc,
        "Vòng đời của một lần giữ chỗ: Active → Converted (thành đơn hàng) hoặc Expired/Cancelled. Vòng đời đơn hàng: "
        "PendingPayment → Paid hoặc Expired; các trạng thái đặc biệt gồm LateSuccessRefundPending, Refunded và RefundPending. "
        "Vòng đời vé: Issued → Revoked. Vòng đời check-in: vé được chấp nhận đúng một lần; các lần quét sau bị từ chối và ghi audit.")
    add_body(doc,
        "Các bất biến nghiệp vụ bắt buộc: tiền lưu bằng số nguyên đơn vị nhỏ nhất kèm mã tiền tệ ISO; timestamp lưu UTC; "
        "sức chứa không được giảm xuống dưới số đã bán hoặc đang giữ hợp lệ; phiên bản sơ đồ đã công bố là bất biến; "
        "một sự kiện thanh toán của provider chỉ được áp dụng đúng một lần; vé không được phát hành trước khi thanh toán "
        "được xác minh; mọi thao tác tài chính và phân quyền đều phải có audit.")
    fig_dir = REPO_ROOT / "docs" / "diagrams" / "usecase"
    add_figure(doc, fig_dir / "uc-full-he-thong-v1.png",
               "Hình 2.1. Sơ đồ use case tổng quan của hệ thống", width_cm=16.0)
    add_note(doc,
        "Nguồn: docs/diagrams/usecase/uc-full-he-thong.drawio. Actor VNPAY chỉ hoạt động khi Payment:Vnpay:Enabled=true; "
        "ở cấu hình MVP hiện tại, provider đang dùng là PayPal.")

    add_h2(doc, "2.6. Kết luận chương II")
    add_body(doc,
        "Chương II đã trình bày tổng quan hệ thống bán vé trực tuyến, các công nghệ sử dụng và phân tích yêu cầu chức năng, "
        "phi chức năng. Hệ thống được chia thành 10 module nghiệp vụ với 284 use case thuộc 28 nhóm, 231 route và 11 DbContext. "
        "Các yêu cầu này là cơ sở để thiết kế kiến trúc, cơ sở dữ liệu và API ở chương tiếp theo.")


def load_db_schema():
    """Đọc schema thật trích từ PostgreSQL (scripts/gen_db_erd.py)."""
    path = REPO_ROOT / "docs" / "datn" / "data" / "db-schema.json"
    if not path.exists():
        return None
    return json.loads(path.read_text(encoding="utf-8"))


def add_database_overview(doc, schema):
    """Mục 3.2.1 — mô hình dữ liệu tổng thể + ERD trích từ DB."""
    add_h3(doc, "3.2.1. Mô hình dữ liệu tổng thể")
    add_body(doc,
        "Cơ sở dữ liệu được thiết kế theo hướng chuẩn hóa, mỗi module sở hữu một DbContext và tập bảng riêng. Các tham chiếu xuyên module "
        "phần lớn là khóa Guid mềm, không dùng foreign key xuyên module; một số trường hợp đặc biệt dùng shadow entity để tạo FK thật "
        "(ví dụ OrderItemLink trong Ticketing, TicketPrincipal trong Admission).")
    if schema:
        total_tables = sum(len(v) for v in schema["schemas"].values())
        total_cols = sum(len(v) for v in schema["columns"].values())
        total_fk = sum(len(v) for v in schema["foreign_keys"].values())
        add_body(doc,
            "Hình dưới đây được trích trực tiếp từ cơ sở dữ liệu đang chạy trong container PostgreSQL 16 "
            "(database ticketing_dev) bằng truy vấn information_schema và pg_constraint, không phải bản vẽ tay. "
            "Kết quả đọc được %d bảng, %d cột và %d khoá ngoại; hai bảng __EFMigrationsHistory mang tính kỹ thuật "
            "của Entity Framework nên không được đưa vào mô tả nghiệp vụ."
            % (total_tables, total_cols, total_fk))
    add_figure(doc, FIG_DIR / "fig-3-4-erd-overview.png",
               "Hình 3.4. ERD tổng thể trích xuất trực tiếp từ PostgreSQL 16", width_cm=16.5)
    add_note(doc,
        "Nguồn: scripts/gen_db_erd.py truy vấn docker exec ticketing-postgres psql với information_schema và "
        "pg_constraint; số liệu đầy đủ lưu ở docs/datn/data/db-schema.json. Các mũi tên là quan hệ 1-N liên module, "
        "số trên mũi tên là số khoá ngoại; quan hệ trong cùng một module thể hiện ở các hình chi tiết phía sau.")
    return total_tables if schema else 0


def add_database_module_figures(doc, schema, start_no):
    """Mục 3.2.2 — ERD chi tiết từng module, mỗi hình kèm mô tả lời."""
    mods = [("Identity", "identity"), ("Auth", "auth"), ("Catalog", "catalog"),
            ("MapDefinition", "mapdefinition"), ("Inventory", "inventory"),
            ("Booking", "booking"), ("Payment", "payment"), ("Ticketing", "ticketing"),
            ("Admission", "admission"), ("Media", "media"),
            ("Notification", "notification"), ("Infrastructure", "infrastructure")]
    by_mod = {}
    if schema:
        for key, cols in schema["columns"].items():
            sch, table = key.split(".", 1)
            mod = ("Identity" if sch == "identity" else
                   "Auth" if sch == "auth" else
                   _module_of_public(table))
            by_mod.setdefault(mod, []).append((table, cols))

    notes = {
        "identity": "Nhóm bảng tài khoản, vai trò, quyền và phiên đăng nhập do ASP.NET Core Identity quản lý; "
                    "users là bảng trung tâm, các bảng còn lại là bảng phụ thuộc trực tiếp hoặc gián tiếp.",
        "auth": "Bốn bảng OpenIddict lưu ứng dụng client, phạm vi, uỷ quyền và token; đây là nơi authorization server "
                "phát hành và kiểm tra access token, refresh token.",
        "catalog": "Danh mục sự kiện, nháp sự kiện, loại sự kiện và địa điểm; events là bảng trung tâm, "
                   "event_category_assignments là bảng nối với event_categories.",
        "mapdefinition": "Sơ đồ ghế theo phiên bản: venues chứa metadata địa điểm, map_versions đóng băng một snapshot, "
                         "map_sections/map_rows/map_seat_definitions mô tả khu vực, hàng và từng ghế.",
        "inventory": "inventory_units là đơn vị bán được (ghế hoặc suất GA), inventory_buckets là dạng sức chứa không đánh số; "
                     "inventory_bucket_holds giữ chỗ cho dạng GA.",
        "booking": "holds và hold_items là bước giữ chỗ tạm; orders, order_items và order_item_seat_allocations là đơn hàng "
                   "chính thức với ảnh chụp giá; booking_idempotency_records chống gửi lặp request tạo đơn.",
        "payment": "payment_attempts ghi giao dịch với cổng thanh toán, payment_provider_events lưu sự kiện webhook đã chuẩn hoá, "
                   "payment_exceptions giữ các trường hợp cần xử lý tay, provider_fee_records và fee_policies phục vụ đối soát phí.",
        "ticketing": "tickets là bảng vé phát hành; ticket_types định nghĩa hạng vé; ticket_type_seat_allocations gắn hạng vé với ghế; "
                     "ticket_qr_issue_audits và ticket_issuance_failures phục vụ kiểm toán và thử lại việc cấp mã QR.",
        "admission": "gates, check_in_assignments và check_ins phục vụ soát vé tại cổng; scan_attempts ghi mọi lần quét để đối soát; "
                     "offline_check_in_* và offline_revoked_admissions phục vụ chế độ ngoại tuyến.",
        "media": "media_assets là metadata tệp, media_variants là các biến thể kích thước, media_upload_sessions và "
                 "media_upload_parts phục vụ tải lên theo từng phần.",
        "notification": "Notifications là bản ghi thông báo, NotificationLogs ghi kết quả gửi từng kênh, "
                        "ScheduledNotifications phục vụ gửi theo lịch, UserNotificationPreferences lưu tuỳ chọn người dùng.",
        "infrastructure": "Các bảng hạ tầng dùng chung: outbox_messages và inbox_messages cho mẫu outbox/inbox, "
                          "các bảng *_rate_limit_counters lưu bộ đếm chống lạm dụng.",
    }

    no = start_no
    for mod, slug in mods:
        path = FIG_DIR / ("fig-3-4-erd-%s.png" % slug)
        if not path.exists():
            continue
        count = len(by_mod.get(mod, []))
        no += 1
        add_figure(doc, path,
                   "Hình 3.%d. ERD module %s (%d bảng)" % (no, mod, count), width_cm=16.5)
        add_body(doc, notes.get(slug, ""), indent=True)
    return no


def _module_of_public(table):
    table = table.lower()
    for mod, prefixes in [
        ("Notification", ("notification", "userdevicetoken", "usernotificationpreference")),
        ("Media", ("media_",)), ("MapDefinition", ("map_",)), ("Inventory", ("inventory_",)),
        ("Admission", ("check_in", "offline_", "gate", "scan_attempt")),
        ("Ticketing", ("ticket",)), ("Payment", ("payment_", "provider_fee", "fee_polic")),
    ]:
        if table.startswith(prefixes):
            return mod
    if table in ("holds", "hold_items", "orders", "order_items",
                 "order_item_seat_allocations", "booking_idempotency_records"):
        return "Booking"
    if table.startswith("event") or table == "venues":
        return "Catalog"
    return "Infrastructure"


def add_database_catalog(doc, schema):
    """Mục 3.2.3 — danh mục bảng đọc từ schema thật."""
    add_h3(doc, "3.2.3. Danh mục bảng và mô tả trường dữ liệu")
    add_body(doc,
        "Bảng dưới đây liệt kê toàn bộ bảng theo module kèm số cột, khoá chính và số khoá ngoại trích từ "
        "information_schema. Chi tiết kiểu dữ liệu và tính chất NULL của từng cột được thể hiện trên các hình ERD "
        "của mục 3.2.2.")
    if not schema:
        add_body(doc, "Chưa có dữ liệu schema để lập bảng danh mục.")
        return

    rows = []
    for key, cols in schema["columns"].items():
        sch, table = key.split(".", 1)
        mod = ("Identity" if sch == "identity" else
               "Auth" if sch == "auth" else _module_of_public(table))
        pk = schema["primary_keys"].get(key, [])
        rows.append([table, mod, str(len(cols)),
                     ", ".join(pk) if pk else "—",
                     str(len(schema["foreign_keys"].get(key, [])))])
    rows.sort(key=lambda r: (r[1], r[0]))

    add_table(doc, ["Bảng", "Module", "Số cột", "Khoá chính", "Số FK"], rows,
              caption="Bảng 3.1. Danh mục bảng theo module (trích từ PostgreSQL)",
              widths=[5.2, 3.0, 1.6, 4.0, 1.4])


def add_database_integrity(doc):
    """Mục 3.2.4 — ràng buộc toàn vẹn."""
    add_h3(doc, "3.2.4. Ràng buộc toàn vẹn")
    for t in [
        "Chống đặt trùng: unique (OrderItemId, Ordinal) trên bảng tickets; unique TicketId trên check_ins.",
        "Chống vượt sức chứa: check constraint held + sold ≤ sellable trên inventory_buckets; transaction + row lock khi giữ chỗ.",
        "Chống allocation sai: unique (OrderItemId, TicketOrdinal) và unique InventoryUnitId trên order_item_seat_allocations.",
        "Toàn vẹn thanh toán: unique provider event key; idempotency key cho các request tạo hold/order.",
        "Toàn vẹn check-in: FK composite (GateId, ShowId) sang gates; check-in chỉ lưu kết quả Accepted.",
    ]:
        add_bullet(doc, t)


def add_chapter3(doc):
    add_h1(doc, "CHƯƠNG III. THIẾT KẾ VÀ TRIỂN KHAI HỆ THỐNG", break_before=True)
    add_h2(doc, "3.1. Kiến trúc hệ thống")
    add_h3(doc, "3.1.1. Kiến trúc modular monolith")
    add_body(doc,
        "Hệ thống sử dụng kiến trúc modular monolith: một ứng dụng backend duy nhất nhưng được chia thành các module nghiệp vụ rõ ràng. "
        "Mỗi module có domain model, application service, persistence và API riêng; các module giao tiếp với nhau qua sự kiện nội bộ "
        "hoặc qua outbox/inbox khi cần tích hợp bất đồng bộ. Cách tiếp cận này giúp giảm độ phức tạp khi triển khai so với microservices, "
        "đồng thời vẫn giữ được ranh giới module để mở rộng sau này.")
    add_h3(doc, "3.1.2. Sơ đồ thành phần")
    add_body(doc,
        "Hệ thống gồm các thành phần: SPA React và máy quét Android WebView ở phía client; Nginx phục vụ SPA và làm reverse proxy; "
        "backend ASP.NET Core gồm API, phiên BFF, SignalR Hub và worker phát hành vé; 10 module nghiệp vụ chạy trong cùng tiến trình; "
        "PostgreSQL là nguồn dữ liệu chính, Redis làm cache, RabbitMQ và MinIO cho một số tích hợp; ngoài ra là các dịch vụ PayPal, "
        "Brevo và FCM cùng bộ giám sát OpenTelemetry, Prometheus và Alertmanager.")
    add_figure(doc, FIG_DIR / "fig-3-1-architecture.png",
               "Hình 3.1. Sơ đồ kiến trúc tổng thể", width_cm=16.5)
    add_note(doc, "Nguồn: production/docker-compose.yml, production/backend/src, docs/00-tong-quan/kien-truc-tong-the.md.")
    add_figure(doc, FIG_DIR / "fig-class-overview.png",
               "Hình 3.2. Sơ đồ lớp nghiệp vụ cốt lõi", width_cm=16.5)
    add_note(doc,
        "Nguồn: docs/diagrams/class/class-00-tong-quan-nghiep-vu.drawio, class-02-catalog, class-05-booking, "
        "class-06-payment, class-07-ticketing, class-08-admission. Bản rút gọn có file .drawio riêng: "
        "docs/datn/diagrams/class-overview.drawio.")
    add_h3(doc, "3.1.3. Luồng xử lý đặt vé")
    for t in [
        "Khách hàng chọn suất diễn và ghế/GA; frontend gọi API kiểm tra tồn kho.",
        "Backend tạo hold, giữ ghế/bucket trong khoảng thời gian giới hạn và trả về holdId.",
        "Khách hàng xác nhận đơn; backend tạo order từ hold, tính giá theo server, chụp allocation ghế.",
        "Khách hàng thanh toán; backend tạo payment attempt và chuyển hướng sang PayPal.",
        "Sau khi provider xác nhận, payment service cập nhật order sang Paid và phát event payment.confirmed.",
        "Ticketing service nhận event, phát hành vé, ký QR và gửi thông báo.",
        "Tại cổng, nhân viên quét QR; admission service kiểm tra vé, chống quét trùng và ghi check-in.",
    ]:
        add_bullet(doc, t)
    add_figure(doc, REPO_ROOT / "docs" / "diagrams" / "sequence" / "by-usecase" / "seq-UC11-05.png",
               "Hình 3.3. Sequence tạo đơn mua vé từ giữ chỗ (UC11-05)", width_cm=16.5)
    add_note(doc,
        "Nguồn: docs/diagrams/sequence/by-usecase/seq-UC11-05.drawio — 144 message, 14 participant; "
        "đối chiếu docs/diagrams/usecase/UC11-05-spec.md.")

    add_h2(doc, "3.2. Thiết kế cơ sở dữ liệu")
    db_schema = load_db_schema()
    add_database_overview(doc, db_schema)
    add_database_module_figures(doc, db_schema, 4)
    add_database_catalog(doc, db_schema)
    add_database_integrity(doc)

    add_h2(doc, "3.3. Thiết kế API")
    add_body(doc,
        "API được thiết kế theo REST, base path /api/v1, trao đổi JSON, có mã lỗi nghiệp vụ chuẩn hóa dạng SCREAMING_SNAKE và "
        "idempotency key cho các request tạo hold/order. Tổng cộng hệ thống có 231 route riêng biệt (229 trên api-host và 2 trên "
        "worker-host), trong đó GET 103, POST 90, PUT 16, DELETE 15, PATCH 3 và 2 route SignalR Hub. Bảng dưới đây liệt kê các "
        "nhóm API chính với endpoint thực tế trong source.")
    add_table(doc,
        ["Nhóm", "Endpoint thực tế", "Mô tả"],
        [
            ["Identity", "POST /api/v1/account/register · /login · /login/mfa", "Đăng ký, đăng nhập, MFA (15 route)"],
            ["Session", "GET /api/v1/session · POST /api/v1/session/refresh", "Phiên BFF, làm mới phiên"],
            ["OpenIddict", "GET /connect/authorize · /connect/token", "Giao thức OAuth/OIDC cho BFF"],
            ["Catalog", "GET /api/catalog/events · POST /api/catalog/events/{id}/submit", "Sự kiện, duyệt, công bố (12 route)"],
            ["Venue / Map", "GET /api/map/venues/{venueId} · POST /api/map/venues/{venueId}/versions", "Sơ đồ và phiên bản"],
            ["Inventory", "GET /api/inventory/shows/{showId}/availability", "Tồn kho GA/ghế, kèm endpoint stream"],
            ["Booking", "POST /api/booking/holds · GET /api/booking/holds/{id}/quote", "Giữ chỗ, báo giá"],
            ["Payment", "POST /api/payments/attempts · POST /api/payments/paypal/capture", "Thanh toán PayPal"],
            ["Ticketing", "GET /api/v1/me/tickets · GET /api/v1/me/tickets/{ticketId}/qr", "Vé của tôi, QR ký ES256"],
            ["Admission", "POST /api/admission/check-ins · /offline-check-in-bundles", "Check-in online và ngoại tuyến"],
            ["Media", "POST /api/media · POST /api/media/large-upload/init", "Upload thường và chunked"],
            ["Notification", "POST /api/notifications · GET /api/notifications/query", "Thông báo, lịch gửi"],
            ["Admin", "GET /api/admin/orders · /api/admin/fee-policies", "Quản trị đơn, phí, chi trả"],
            ["Outbox", "GET /api/v1/outbox/backlog · /quarantine", "Giám sát hàng chờ"],
            ["SignalR", "/hubs/availability · /hubs/notifications", "Realtime tồn kho và thông báo"],
        ],
        caption="Bảng 3.2. Các nhóm API chính",
        widths=[2.4, 7.6, 4.0],
    )
    add_note(doc,
        "Nguồn: docs/diagrams/usecase/ENDPOINT-COVERAGE.csv. OpenAPI hiện có 71 path, chưa bao phủ đủ 231 route; "
        "file mô tả hợp đồng vẫn ở trạng thái draft.")

    add_h2(doc, "3.4. Thiết kế giao diện")
    add_body(doc,
        "Giao diện được thiết kế theo hướng đơn giản, dễ sử dụng, ưu tiên thiết bị di động. Các màn hình chính gồm:")
    for t in [
        "Trang chủ và danh mục sự kiện: tìm kiếm, lọc theo danh mục, xem banner.",
        "Chi tiết sự kiện: thông tin, suất diễn, hạng vé, sơ đồ ghế.",
        "Chọn ghế/GA: hiển thị sơ đồ, trạng thái ghế, giỏ vé.",
        "Thanh toán: chọn PayPal, nhập thông tin, xác nhận.",
        "Vé của tôi: danh sách vé, xem QR, tải vé.",
        "Màn hình check-in: quét QR, thông báo kết quả, xử lý offline.",
        "Trang quản trị: sự kiện, đơn hàng, người dùng, vai trò, audit.",
    ]:
        add_bullet(doc, t)
    add_figure(doc, REPO_ROOT / "docs" / "datn" / "screenshots" / "datn-04-booking-seat.png",
               "Hình 3.17. Giao diện chọn ghế trên sơ đồ", width_cm=16.0)
    add_figure(doc, REPO_ROOT / "docs" / "datn" / "screenshots" / "datn-03-event-detail.png",
               "Hình 3.18. Trang chi tiết sự kiện", width_cm=16.0)
    add_note(doc,
        "Ảnh chụp từ stack Docker Compose chạy local ngày 16/11/2026 (frontend http://localhost:3000, API http://localhost:5000, "
        "PostgreSQL 16 trong container). Màn hình thanh toán và vé/QR chưa có ảnh vì môi trường local chưa cấu hình PayPal sandbox; "
        "đây là hạn chế đã ghi ở mục Kết luận.")

    add_h2(doc, "3.5. Bảo mật")
    add_body(doc,
        "Hệ thống dùng ASP.NET Core Identity cho tài khoản và OpenIddict làm authorization server OAuth 2.0 / OpenID Connect. "
        "Trình duyệt đi qua mô hình BFF: không nhận access token hay refresh token, chỉ giữ cookie phiên opaqu. Các biện pháp "
        "chính được áp dụng:")
    for t in [
        "Phiên đăng nhập: cookie ticketing_session (HttpOnly, SameSite=Lax, Secure theo Request.IsHttps); access token 10 phút, refresh token 14 ngày; hệ thống chỉ ghi nhận token có được đổi hay không, việc luân chuyển token do authorization server quản lý.",
        "Chống CSRF: cookie XSRF-TOKEN kết hợp header X-XSRF-TOKEN; thiếu token trả 400, sai token trả 403 với mã nghiệp vụ 2005 (CsrfInvalid).",
        "Phân quyền: RBAC kết hợp resource scope theo OrganizationId; API không tin organizationId/eventId do client khai báo.",
        "MFA: TOTP và 10 recovery code do ASP.NET Core Identity quản lý; chính sách PrivilegedMfa áp dụng cho các endpoint khai báo là đặc quyền và không phân biệt vai trò; bằng chứng xác thực mạnh là cookie ticketing_auth hạn 30 phút.",
        "Chống lạm dụng: rate limit fixed window theo IP và actor — login 60/phút, account 30/phút, MFA 10/phút theo actor, admin 300/phút theo IP và 120/phút theo actor.",
        "Vé QR: ký bằng ES256 (ECDSA P-256, SHA-256), chữ ký dạng R‖S 64 byte; không lưu token trong DB; chống dùng lại bằng tokenVersion.",
        "Thanh toán: xác minh chữ ký webhook qua API verify-webhook-signature của PayPal, lưu bản ghi sự kiện đã chuẩn hoá sáu trường để chống trùng và đối soát, đối chiếu số tiền, không tin payload chưa xác minh.",
        "Bảo vệ dữ liệu: không ghi password/token/OTP vào log; che thông tin nhạy cảm khi hiển thị; secret quản lý qua biến môi trường.",
        "Audit: ghi MFA (bật, tắt, đăng nhập), thu hồi phiên do quản trị viên, thay đổi vai trò và quyền, duyệt sự kiện và hoàn tiền; check-in dùng bảng riêng (check_ins, scan_attempts), còn đăng nhập không ghi audit.",
    ]:
        add_bullet(doc, t)
    add_note(doc,
        "Nguồn: docs/adr/011-aspnet-identity-openiddict-auth-contract.md, docs/security/threat-model.md, "
        "production/backend/src/Modules/Ticketing.Identity, Ticketing.Ticketing/Application/Qr/TicketQrSigner.cs.")

    add_h2(doc, "3.6. Kiểm thử và đánh giá")
    add_body(doc,
        "Kiểm thử được tổ chức theo nhiều mức. Backend có 8 project test với 1.407 test method (1.345 [Fact] và 62 [Theory], "
        "kèm 246 [InlineData]); frontend có 492 lượt it() trong 61 file test. Toàn bộ test được chạy bằng scripts/test.ps1 với mỗi suite "
        "một process riêng để tránh xung đột phiên bản assembly.")
    add_table(doc,
        ["Mức kiểm thử", "Phạm vi", "Công cụ"],
        [
            ["Unit test", "Domain và application service của từng module", "xUnit"],
            ["Integration test", "API, EF Core, PostgreSQL thật (fixture tự tạo DB test)", "WebApplicationFactory, Npgsql"],
            ["Concurrency test", "Giữ chỗ, phát hành vé, check-in đồng thời", "PostgreSQL fixture + test chuyên biệt"],
            ["Frontend test", "Component, route, store", "Vitest + Testing Library"],
            ["Load test", "inventory-holds, admission-check-in", "k6 (2 kịch bản)"],
            ["Security test", "CSRF, rate limit, phân quyền, MFA", "Test tích hợp"],
        ],
        caption="Bảng 3.3. Các mức kiểm thử",
        widths=[3.0, 7.0, 4.0],
    )
    add_note(doc,
        "Nguồn: production/tests/README.md, scripts/test.ps1, production/load-tests/. Repo chỉ lưu hai tệp kết quả chạy .trx ngày "
        "14/08/2026 (một tệp 3/4 pass, một tệp 4/4 pass) cho một suite nhỏ, không phải lần chạy đầy đủ; chưa có kết quả load test. "
        "Số liệu trong báo cáo là số lượng test đếm được từ source, không phải kết quả thực thi.")
    add_body(doc,
        "Kết quả đánh giá cần mô tả: mức độ hoàn thành mục tiêu, các chức năng đã triển khai, các bài toán đã giải quyết (chống "
        "đặt trùng, toàn vẹn dữ liệu, bảo mật) và các hạn chế còn lại.")

    add_h2(doc, "3.7. Triển khai và vận hành")
    for t in [
        "Đóng gói: backend và frontend được build thành Docker image; PostgreSQL, RabbitMQ, Redis, MinIO chạy trong Docker Compose.",
        "Cấu hình: connection string, OpenIddict, PayPal, Brevo, FCM và khóa ký QR được cấu hình qua biến môi trường hoặc file secret.",
        "Migration: chạy dotnet run --no-build -c Release -- --migrate (scripts/migrate.ps1) theo thứ tự Identity, Auth, Notification, Media, Inventory, MapDefinition, Catalog, Booking, Payment, Ticketing, Admission dưới advisory lock; production bắt buộc Deployment:Tier=production vì khi đó ApplyOnStartup=true bị chặn cứng.",
        "Vận hành: health check /health/live và /health/ready, log có correlation ID, metrics Prometheus, alert Alertmanager, backup PostgreSQL.",
        "CI/CD: 11 job gồm build backend/frontend, test PostgreSQL, security scan, build image và deploy; có workflow riêng cho pull request và migration được chạy hai lần kèm test migration đồng thời.",
        "Bảo mật hạ tầng: mọi port chỉ bind loopback, TLS ở lớp proxy, secret không nằm trong image.",
        "Truy cập: hệ thống hiện chạy local qua Docker Compose tại http://localhost:3000; link public đang chờ cấp.",
    ]:
        add_bullet(doc, t)
    add_figure(doc, FIG_DIR / "fig-3-7-deployment.png",
               "Hình 3.19. Sơ đồ triển khai với Docker Compose", width_cm=16.5)
    add_note(doc,
        "Nguồn: production/docker-compose.yml, .github/workflows/ci.yml, docs/runbooks/, "
        "docs/00-tong-quan/van-hanh-chung.md.")


def add_chapter4_usecases(doc):
    add_h1(doc, "CHƯƠNG IV. ĐẶC TẢ USE CASE CHI TIẾT", break_before=True)

    add_h2(doc, "4.0 Giới thiệu chương")
    add_body(doc,
        "Chương này trình bày đặc tả chi tiết các use case cốt lõi đã được chọn từ danh mục "
        "use case đã đóng băng (docs/datn/10-core-usecase-catalog.md). Danh mục đầy đủ gồm 29 use case "
        "thuộc 9 nhóm 07–15; chương này đặc tả 24 use case, năm use case còn lại là bước trung gian "
        "hoặc bước đọc lại của use case khác nên được gộp vào use case tương ứng. Mỗi use case có một mã "
        "ổn định dạng UCxx-yy và một sequence diagram đánh số SEQ-UCxx-yy tương ứng.")
    add_body(doc,
        "Cách đọc: mỗi nhóm mở đầu bằng sơ đồ use case của nhóm đặt trên trang ngang, sau đó là "
        "đặc tả từng use case theo đúng năm mục — (1) tóm tắt chức năng, (2) đặc tả use case dạng bảng "
        "thuộc tính, (3) sequence diagram kèm mô tả lời luồng tương tác, (4) dữ liệu sử dụng và "
        "(5) API và phân quyền. Hai mục cuối được viết dưới dạng văn xuôi, mô tả bảng ghi và bảng đọc, "
        "ràng buộc toàn vẹn, endpoint, handler và cơ chế phân quyền của use case. Danh mục cột đầy đủ "
        "của toàn bộ 77 bảng được tập hợp ở mục 3.2.3 cùng các hình ERD trích trực tiếp từ cơ sở dữ liệu, "
        "vì vậy không lặp lại danh sách cột trong từng use case. Sơ đồ use case của nhóm đặt trên trang "
        "ngang và hiển thị toàn bộ use case của nhóm; những use case không được đặc tả riêng đã được nêu "
        "lý do ở đầu mỗi nhóm. Sequence diagram của từng use case đặt trong luồng văn bản, kèm chú thích "
        "và nguồn.")
    add_body(doc,
        "Những điểm chưa đủ căn cứ được đánh dấu “Cần xác nhận” thay vì suy diễn. Nhóm 15 chỉ trình bày "
        "luồng check-in trực tuyến theo đúng phạm vi catalog; nhánh soát ngoại tuyến bị loại bằng tiêu "
        "chí L3 và được giải thích ở mục 4.1.")

    md_dir = REPO_ROOT / "docs" / "datn" / "usecases"
    md_files = sorted(md_dir.glob("nhom-*.md"))
    stats = render_usecase_chapter(
        doc, md_files, docx_dir=str(REPO_ROOT / "docs"),
        fig_no=0, tbl_no=0, chapter=4)
    print("usecase chapter: %(uc)d UC, %(fig)d figures, %(tbl)d tables" % stats)


def add_conclusion(doc):
    add_h1(doc, "KẾT LUẬN VÀ HƯỚNG PHÁT TRIỂN", break_before=True)
    add_h2(doc, "Kết luận")
    add_body(doc,
        "Đồ án đã xây dựng hệ thống quản lý bán vé sự kiện trực tuyến theo kiến trúc modular monolith với 10 module nghiệp vụ, "
        "11 DbContext và 67 DbSet. Backend dùng ASP.NET Core trên .NET 10, frontend dùng React 18 và TypeScript, dữ liệu chính "
        "là PostgreSQL 16. Hệ thống hiện có 231 route thuộc 28 nhóm chức năng với 284 use case, được kiểm chứng bằng 1.407 test "
        "method ở backend và 492 lượt kiểm thử ở frontend.")
    add_body(doc,
        "Các bài toán cốt lõi đã được giải quyết: chống đặt trùng bằng giữ chỗ có thời hạn kết hợp ràng buộc duy nhất ở cơ sở dữ liệu; "
        "toàn vẹn dữ liệu bằng transaction và cơ chế outbox/inbox; thanh toán an toàn bằng xác minh chữ ký webhook và idempotency key; "
        "kiểm soát vé bằng QR ký ES256 với tokenVersion chống dùng lại. Ở phạm vi MVP, hệ thống đáp ứng được luồng bán vé khép kín "
        "từ khám phá sự kiện đến check-in tại cổng.")
    add_body(doc,
        "Cần nhấn mạnh rằng các kết quả trên là kết quả của quá trình phát triển và kiểm thử tự động trong phạm vi đồ án; hệ thống "
        "chưa được vận hành ở môi trường production thật, nên các chỉ số phi chức năng vẫn là mục tiêu thiết kế chứ chưa phải số "
        "liệu đo được trên tải thực tế.")
    add_h2(doc, "Hạn chế")
    for t in [
        "Chưa có bằng chứng runtime ở quy mô production: migration chưa được rehearsal trên dữ liệu production, chưa có smoke test staging đầy đủ.",
        "Thanh toán: PayPal sandbox E2E chưa được chạy trong đợt triển khai này; VNPAY đang tạm hoãn theo quyết định phạm vi MVP.",
        "Kiểm thử tải mới dừng ở kịch bản k6, chưa có báo cáo kết quả; các chỉ số p50/p95/p99 là mục tiêu thiết kế, chưa đo.",
        "Check-in ngoại tuyến có code nhưng chưa được đóng go-live; đồng bộ nhiều máy quét và QR động vẫn thuộc hướng phát triển.",
        "Chưa hỗ trợ hoàn tiền một phần, chưa có guest checkout, chưa có ví điện tử hay chương trình khách hàng thân thiết.",
        "Tài liệu OpenAPI mới bao phủ 71/231 route, chưa phải hợp đồng đầy đủ cho toàn hệ thống.",
    ]:
        add_bullet(doc, t)
    add_h2(doc, "Hướng phát triển")
    for t in [
        "Hoàn thiện bằng chứng runtime: chạy load test k6, E2E PayPal sandbox, rehearsal migration trên PostgreSQL giống production.",
        "Mở rộng phương thức thanh toán và tiền tệ; hoàn thiện quy trình đối soát và hoàn tiền một phần.",
        "Hoàn thiện check-in ngoại tuyến, đồng bộ đa thiết bị và QR động để tăng mức bảo mật.",
        "Bổ sung ứng dụng di động, PWA và đa ngôn ngữ cho khách hàng.",
        "Tăng cường phân tích dữ liệu, báo cáo doanh thu và dự báo nhu cầu.",
        "Hoàn thiện OpenAPI và CI/CD, giám sát, tối ưu hiệu năng theo số liệu đo thực tế.",
    ]:
        add_bullet(doc, t)


def add_references(doc):
    add_h1(doc, "TÀI LIỆU THAM KHẢO", break_before=True)
    refs = [
        "Microsoft, “ASP.NET Core documentation,” 2026. [Online]. Available: https://learn.microsoft.com/aspnet/core/",
        "Microsoft, “Entity Framework Core documentation,” 2026. [Online]. Available: https://learn.microsoft.com/ef/core/",
        "PostgreSQL Global Development Group, “PostgreSQL 16 Documentation,” 2026. [Online]. Available: https://www.postgresql.org/docs/16/",
        "Meta, “React documentation,” 2026. [Online]. Available: https://react.dev/",
        "W3C, “Web Content Accessibility Guidelines (WCAG) 2.1,” 2018.",
        "OWASP, “OWASP Top 10,” 2021.",
        "Docker, “Docker Compose documentation,” 2026. [Online]. Available: https://docs.docker.com/compose/",
        "RabbitMQ, “RabbitMQ documentation,” 2026. [Online]. Available: https://www.rabbitmq.com/docs/",
        "OpenIddict, “OpenIddict documentation,” 2026. [Online]. Available: https://documentation.openiddict.com/",
        "Microsoft, “ASP.NET Core SignalR documentation,” 2026. [Online]. Available: https://learn.microsoft.com/aspnet/core/signalr/",
        "Grafana Labs, “k6 documentation,” 2026. [Online]. Available: https://grafana.com/docs/k6/",
        "OWASP, “OWASP Application Security Verification Standard 4.0,” 2020.",
        "Trường Đại học Xây dựng Hà Nội, “Quy định tổ chức thực hiện và đánh giá Đồ án tốt nghiệp,” 2026.",
    ]
    for i, ref in enumerate(refs, 1):
        p = doc.add_paragraph()
        p.paragraph_format.first_line_indent = Cm(0)
        p.paragraph_format.left_indent = Cm(1.0)
        p.paragraph_format.first_line_indent = Cm(-1.0)
        p.paragraph_format.space_after = Pt(0)
        r = p.add_run(f"[{i}] {ref}")
        set_font(r, 12)


def add_appendix(doc):
    add_h1(doc, "PHỤ LỤC", break_before=True)
    add_h2(doc, "Phụ lục A. Danh mục API theo controller")
    csv_path = REPO_ROOT / "docs" / "diagrams" / "usecase" / "ENDPOINT-COVERAGE.csv"
    counts = Counter()
    if csv_path.exists():
        with open(csv_path, encoding="utf-8-sig") as fh:
            for row in csv.DictReader(fh):
                counts[row["owner"]] += 1
    rows = [[name, str(n)] for name, n in sorted(counts.items(), key=lambda kv: (-kv[1], kv[0]))]
    rows.append(["Tổng cộng", str(sum(counts.values()))])
    add_table(doc,
        ["Controller / nhóm", "Số route"],
        rows,
        caption="Bảng A.1. Số route theo controller",
        widths=[11.0, 3.0],
    )
    add_note(doc,
        "Danh sách chi tiết 231 route kèm file source và số dòng nằm ở docs/diagrams/usecase/ENDPOINT-COVERAGE.csv.")

    add_h2(doc, "Phụ lục B. Hướng dẫn cài đặt nhanh")
    for t in [
        "Yêu cầu: .NET SDK 10.0.402, Node.js 24, Docker Desktop, PostgreSQL 16.",
        "Clone mã nguồn và cài đặt dependencies: dotnet restore; cd production/frontend && npm install.",
        "Cấu hình ConnectionStrings, OpenIddict, PayPal, Brevo, FCM và khóa ký QR trong appsettings.json hoặc biến môi trường.",
        "Khởi động hạ tầng: docker compose -f production/docker-compose.yml up -d --build.",
        "Chạy migration: dotnet run --no-build -c Release --project src/Ticketing.Api -- --migrate (tương đương scripts/migrate.ps1).",
        "Chạy backend: dotnet run --project src/Ticketing.Api.",
        "Chạy frontend: cd production/frontend && npm run dev (cổng 5173).",
        "Truy cập http://localhost:3000 khi chạy bằng Docker Compose; kiểm tra health tại http://localhost:5000/health/ready.",
        "Đăng nhập bằng tài khoản seed hoặc tài khoản admin do hệ thống khởi tạo.",
        "Link public của hệ thống đang chờ cấp; ở thời điểm viết báo cáo, hệ thống mới chạy ở môi trường local.",
    ]:
        add_bullet(doc, t)

    add_h2(doc, "Phụ lục C. Hình ảnh giao diện")
    add_body(doc,
        "Các ảnh dưới đây chụp từ stack Docker Compose chạy local ngày 16/11/2026. Ảnh gốc lưu tại docs/datn/screenshots/.")
    add_figure(doc, REPO_ROOT / "docs" / "datn" / "screenshots" / "datn-01-home.png",
               "Hình C.1. Trang chủ", width_cm=16.0)
    add_figure(doc, REPO_ROOT / "docs" / "datn" / "screenshots" / "datn-02-catalog.png",
               "Hình C.2. Danh mục sự kiện", width_cm=16.0)
    add_figure_placeholder(doc, "Hình C.3. Thanh toán (chờ môi trường PayPal sandbox)")
    add_figure_placeholder(doc, "Hình C.4. Vé điện tử và mã QR (chờ đơn thanh toán)")

    add_h2(doc, "Phụ lục D. Nhật ký thực hiện ĐATN")
    add_table(doc,
        ["Tuần", "Nội dung công việc", "Kết quả"],
        [
            ["1–2", "Khảo sát, phân tích yêu cầu, kiểm kê tài liệu", "Use case, yêu cầu chức năng"],
            ["3–4", "Thiết kế kiến trúc, CSDL, API", "Sơ đồ kiến trúc, ERD, danh mục API"],
            ["5–6", "Triển khai Identity, Catalog, MapDefinition", "API quản lý sự kiện, sơ đồ ghế"],
            ["7–8", "Triển khai Inventory, Booking", "Giữ chỗ, đặt hàng"],
            ["9–10", "Triển khai Payment, Ticketing", "Thanh toán, phát hành vé"],
            ["11–12", "Triển khai Admission, Media, Notification", "Check-in, upload, thông báo"],
            ["13–14", "Kiểm thử, viết báo cáo", "Test case, báo cáo"],
            ["15", "Hoàn thiện, bảo vệ", "Bản cuối"],
        ],
        caption="Bảng D.1. Nhật ký thực hiện đồ án",
        widths=[1.5, 6.5, 6.0],
    )
    add_body(doc, "Sinh viên cập nhật lại bảng nhật ký theo đúng tiến độ thực tế và đính kèm minh chứng (commit, ảnh chụp màn hình, biên bản).")


# ---------------------------------------------------------------------------
# Build
# ---------------------------------------------------------------------------

def set_core_properties(doc):
    cp = doc.core_properties
    cp.title = "Xây dựng hệ thống quản lý bán vé sự kiện trực tuyến"
    cp.subject = "Báo cáo đồ án tốt nghiệp"
    cp.author = "[Họ và tên]"
    cp.keywords = "bán vé trực tuyến; đặt vé; ASP.NET Core; React; PostgreSQL; QR code"
    cp.comments = "Báo cáo mẫu theo Mẫu ĐATN-14, Trường Đại học Xây dựng Hà Nội."


def build():
    doc = Document()
    setup_styles(doc)
    setup_section(doc.sections[0])

    # Section 1: cover (no page number)
    add_cover(doc)

    # Section 2: front matter (Roman page numbers)
    sec2 = doc.add_section(WD_SECTION.NEW_PAGE)
    setup_section(sec2)
    add_page_number_footer(sec2, "lowerRoman", 1)
    add_comment_page(doc, "NHẬN XÉT CỦA NGƯỜI HƯỚNG DẪN", "Giảng viên hướng dẫn", break_before=False)
    add_comment_page(doc, "NHẬN XÉT CỦA NGƯỜI PHẢN BIỆN", "Người phản biện", break_before=True)
    add_abstract(doc)
    add_task_page(doc)
    add_preface(doc)
    add_declaration(doc)
    add_toc_page(doc)

    # Section 3: main body (Arabic page numbers, start at 1)
    sec3 = doc.add_section(WD_SECTION.NEW_PAGE)
    setup_section(sec3)
    add_page_number_footer(sec3, "decimal", 1)
    add_chapter1(doc)
    add_chapter2(doc)
    add_chapter3(doc)
    add_chapter4_usecases(doc)
    add_conclusion(doc)
    add_references(doc)
    add_appendix(doc)

    set_update_fields(doc)
    set_core_properties(doc)
    doc.save(OUT_PATH)
    print("saved:", OUT_PATH)


if __name__ == "__main__":
    build()