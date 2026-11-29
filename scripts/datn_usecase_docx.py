"""Render the DATN use-case Markdown specs into a DOCX chapter.

The module is deliberately self-contained: it only depends on ``python-docx``
and ``Pillow``.  The report generator passes the python-docx ``Document`` and
gets back updated figure/table counters.

Layout rules implemented here (per the report requirements):

* every diagram goes on its own **landscape** page, opened and closed by a
  section break, so the page break exists before *and* after the figure;
* body text keeps running in portrait between figures;
* every figure/table carries a numbered caption (``Hình 4.N`` / ``Bảng 4.N``)
  plus an explicit source line.
"""

from __future__ import annotations

import re
from pathlib import Path

import html

from PIL import Image
from docx.enum.section import WD_ORIENT, WD_SECTION
from docx.enum.table import WD_TABLE_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Mm, Pt, RGBColor
from docx.opc.constants import RELATIONSHIP_TYPE as RT

FONT = "Times New Roman"
MONO = "Consolas"
BLACK = RGBColor(0, 0, 0)
GRAY = RGBColor(0x59, 0x59, 0x59)
HDR_FILL = "D9D9D9"
CODE_FILL = "F2F2F2"

# Groups of the frozen catalog: (code, Vietnamese name, group-diagram file).
GROUPS = [
    ("07", "Khám phá sự kiện và chọn vé", "uc-07-1-kham-pha-su-kien.png"),
    ("08", "Quản lý và duyệt sự kiện", "uc-08-1-quan-ly-su-kien.png"),
    ("09", "Quản lý địa điểm và sơ đồ ghế", "uc-09-1-dia-diem-so-do-ghe.png"),
    ("10", "Quản lý suất diễn và hạng vé", "uc-10-1-suat-dien-hang-ve.png"),
    ("11", "Giữ chỗ và đặt đơn mua vé", "uc-11-1-giu-chon-dat-don.png"),
    ("12", "Thanh toán và xác nhận từ cổng", "uc-12-1-thanh-toan-paypal.png"),
    ("13", "Xem và phát hành vé QR", "uc-13-1-xem-ve-qr.png"),
    ("14", "Vận hành cổng và phân công soát vé", "uc-14-1-van-hanh-cong.png"),
    ("15", "Soát vé trực tuyến, ngoại tuyến và Android", "uc-15-1-soat-ve-truc-tuyen.png"),
]

HEADING_RE = re.compile(r"^(#{1,6})\s+(.*)$")
UC_RE = re.compile(r"^##\s+(UC\d\d-\d\d)\s*[—-]\s*(.+)$")
IMAGE_RE = re.compile(r"^!\[([^\]]*)\]\(([^)]+)\)\s*$")
LINK_RE = re.compile(r"\[([^\]]+)\]\(([^)]+)\)")
TABLE_SEP_RE = re.compile(r"^\s*\|?[\s:|-]+\|?\s*$")
LIST_RE = re.compile(r"^(\s*)[-*]\s+(.*)$")
OL_RE = re.compile(r"^(\s*)(\d+)\.\s+(.*)$")
SOURCE_RE = re.compile(r"^\*?\s*(Nguồn|Ảnh chụp|Nguồn ảnh)\b", re.IGNORECASE)

INLINE_RE = re.compile(r"(\*\*.+?\*\*|`[^`]+`|\[[^\]]+\]\([^)]+\)|\*[^*\n]+\*)")


# ---------------------------------------------------------------------------
# Low-level formatting helpers
# ---------------------------------------------------------------------------

def _set_font(run, size=13, bold=False, italic=False, color=None, mono=False):
    name = MONO if mono else FONT
    run.font.name = name
    rpr = run._element.get_or_add_rPr()
    rfonts = rpr.get_or_add_rFonts()
    for attr in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"):
        rfonts.set(qn(attr), name)
    run.font.size = Pt(size)
    run.bold = bold
    run.italic = italic
    if color is not None:
        run.font.color.rgb = color


def _shade(element_pr, fill):
    shd = OxmlElement("w:shd")
    shd.set(qn("w:val"), "clear")
    shd.set(qn("w:color"), "auto")
    shd.set(qn("w:fill"), fill)
    element_pr.append(shd)


def _para(doc, text="", size=13, bold=False, italic=False, color=None,
          align=WD_ALIGN_PARAGRAPH.JUSTIFY, indent=1.0, before=0, after=0,
          keep_next=False, line=1.3):
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.alignment = align
    pf.first_line_indent = Cm(indent)
    pf.left_indent = Cm(0)
    pf.space_before = Pt(before)
    pf.space_after = Pt(after)
    pf.line_spacing = line
    pf.keep_with_next = keep_next
    if text:
        _set_font(p.add_run(text), size, bold=bold, italic=italic, color=color)
    return p


def _add_hyperlink(paragraph, url, text, size=11, color=GRAY):
    r_id = paragraph.part.relate_to(url, RT.HYPERLINK, is_external=True)
    link = OxmlElement("w:hyperlink")
    link.set(qn("r:id"), r_id)
    run = OxmlElement("w:r")
    rpr = OxmlElement("w:rPr")
    rfonts = OxmlElement("w:rFonts")
    for attr in ("w:ascii", "w:hAnsi", "w:eastAsia", "w:cs"):
        rfonts.set(qn(attr), FONT)
    rpr.append(rfonts)
    sz = OxmlElement("w:sz"); sz.set(qn("w:val"), str(int(size * 2))); rpr.append(sz)
    c = OxmlElement("w:color"); c.set(qn("w:val"), "1F4E79"); rpr.append(c)
    u = OxmlElement("w:u"); u.set(qn("w:val"), "single"); rpr.append(u)
    run.append(rpr)
    t = OxmlElement("w:t")
    t.set(qn("xml:space"), "preserve")
    t.text = text
    run.append(t)
    link.append(run)
    paragraph._p.append(link)


def add_inline(paragraph, text, size=13, bold=False, italic=False, color=None,
               base_dir=None):
    """Render **bold**, `code`, *italic* and [text](link) inside a paragraph."""
    for part in INLINE_RE.split(text):
        if not part:
            continue
        b, it, mono = bold, italic, False
        chunk = part
        m = LINK_RE.fullmatch(part)
        if part.startswith("**") and part.endswith("**") and len(part) > 4:
            chunk, b = part[2:-2], True
        elif part.startswith("`") and part.endswith("`") and len(part) > 2:
            chunk, mono = part[1:-1], True
        elif m:
            chunk = m.group(1)
            target = m.group(2)
            if base_dir is not None and not re.match(r"^[a-z]+://", target):
                target = _portable(target, base_dir)
            _add_hyperlink(paragraph, target, chunk, size=size)
            continue
        elif part.startswith("*") and part.endswith("*") and len(part) > 2:
            chunk, it = part[1:-1], True
        run = paragraph.add_run(chunk)
        _set_font(run, size, bold=b, italic=it, color=color, mono=mono)


def _portable(target, base_dir):
    """Rewrite a Markdown-relative link so it works from the DOCX location."""
    target = target.split("#")[0]
    if not target:
        return ""
    resolved = (base_dir / target).resolve()
    try:
        return Path(resolved).relative_to(_DOCX_DIR).as_posix()
    except ValueError:
        return resolved.as_posix()


# ---------------------------------------------------------------------------
# Sections: portrait / landscape
# ---------------------------------------------------------------------------

def _strip_page_restart(section):
    sectPr = section._sectPr
    pg = sectPr.find(qn("w:pgNumType"))
    if pg is not None and pg.get(qn("w:start")) is not None:
        del pg.attrib[qn("w:start")]


def new_section(doc, landscape: bool):
    """Open a new page; ``landscape`` also swaps the page rectangle."""
    sec = doc.add_section(WD_SECTION.NEW_PAGE)
    if landscape:
        sec.orientation = WD_ORIENT.LANDSCAPE
        sec.page_width, sec.page_height = Mm(297), Mm(210)
        sec.left_margin = Cm(1.8)
        sec.right_margin = Cm(1.8)
        sec.top_margin = Cm(1.6)
        sec.bottom_margin = Cm(1.5)
    else:
        sec.orientation = WD_ORIENT.PORTRAIT
        sec.page_width, sec.page_height = Mm(210), Mm(297)
        sec.top_margin = Cm(2.0)
        sec.bottom_margin = Cm(2.0)
        sec.left_margin = Cm(3.0)
        sec.right_margin = Cm(1.5)
    sec.header_distance = Cm(1.0)
    sec.footer_distance = Cm(1.0)
    _strip_page_restart(sec)
    return sec


def add_picture_fitted(doc, image_path, max_w_cm, max_h_cm, alt=None):
    with Image.open(image_path) as im:
        px_w, px_h = im.size
    ratio = px_w / px_h
    width = max_w_cm
    height = width / ratio
    if height > max_h_cm:
        height = max_h_cm
        width = height * ratio
    p = doc.add_paragraph()
    p.alignment = WD_ALIGN_PARAGRAPH.CENTER
    pf = p.paragraph_format
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0)
    pf.space_before = Pt(0)
    pf.space_after = Pt(0)
    pf.keep_with_next = True
    shape = p.add_run().add_picture(str(image_path), width=Cm(width),
                                    height=Cm(height))
    if alt:
        docPr = shape._inline.docPr
        docPr.set("descr", alt)
        docPr.set("title", alt[:120])
    return width, height


# ---------------------------------------------------------------------------
# Counters / captions
# ---------------------------------------------------------------------------

class Ctx:
    def __init__(self, fig_no=0, tbl_no=0, chapter=4):
        self.fig_no = fig_no
        self.tbl_no = tbl_no
        self.chapter = chapter
        self.docx_dir = None
        self.diagrams_dir = None

    def next_fig(self):
        self.fig_no += 1
        return f"Hình {self.chapter}.{self.fig_no}."

    def next_tbl(self):
        self.tbl_no += 1
        return f"Bảng {self.chapter}.{self.tbl_no}."


def add_caption(doc, label, text, style="CaptionHinh"):
    p = doc.add_paragraph(style=style)
    pf = p.paragraph_format
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0)
    pf.space_before = Pt(6)
    pf.space_after = Pt(3)
    pf.line_spacing = 1.0
    r = p.add_run(f"{label} {text}" if label else text)
    _set_font(r, 11, bold=True)
    return p


def add_note(doc, text, base_dir=None):
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0)
    pf.space_before = Pt(0)
    pf.space_after = Pt(6)
    pf.line_spacing = 1.0
    add_inline(p, text, size=10.5, italic=True, color=GRAY, base_dir=base_dir)
    return p


def add_bullet(doc, text, base_dir=None, marker="•", level=0):
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.LEFT
    pf.left_indent = Cm(1.0 + 0.6 * level)
    pf.first_line_indent = Cm(-0.5)
    pf.space_before = Pt(0)
    pf.space_after = Pt(0)
    pf.line_spacing = 1.3
    _set_font(p.add_run(marker + "\t"), 13)
    add_inline(p, text, size=13, base_dir=base_dir)
    return p


def _wrap_code_line(line, limit=84, indent="    "):
    """Hard-wrap a source line so it can never exceed the text column."""
    if len(line) <= limit:
        return [line]
    out, rest = [], line
    guard = 0
    while len(rest) > limit:
        guard += 1
        if guard > 500:            # defensive: never loop forever
            out.append(rest[:limit])
            rest = rest[limit:]
            break
        cut = rest.rfind(" ", 0, limit)
        if cut <= len(indent):     # only the indent is inside the window
            cut = limit
        out.append(rest[:cut])
        rest = indent + rest[cut:].lstrip()
        if rest == indent:         # nothing left but the indent
            rest = ""
            break
    if rest:
        out.append(rest)
    return out


def add_code_block(doc, code, size=9):
    lines = code.split("\n")
    while lines and not lines[-1].strip():
        lines.pop()
    wrapped = []
    for line in lines:
        wrapped.extend(_wrap_code_line(line) if line.strip() else [" "])
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.LEFT   # never justify: manual breaks would stretch
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0.4)
    pf.space_before = Pt(4)
    pf.space_after = Pt(8)
    pf.line_spacing = 1.0
    _shade(p._p.get_or_add_pPr(), CODE_FILL)
    run = p.add_run()
    for i, line in enumerate(wrapped):
        if i:
            run.add_break()
        run.add_text(line if line.strip() else " ")
    _set_font(run, size, mono=True)
    return p


def add_md_table(doc, headers, rows, widths=None, caption=None, ctx=None,
                 size=11):
    if caption and ctx is not None:
        add_caption(doc, ctx.next_tbl(), caption, style="Caption")
    ncols = len(headers)
    table = doc.add_table(rows=1, cols=ncols)
    table.style = "Table Grid"
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.autofit = False
    hdr = table.rows[0]
    for i, text in enumerate(headers):
        cell = hdr.cells[i]
        cell.text = ""
        p = cell.paragraphs[0]
        p.alignment = WD_ALIGN_PARAGRAPH.CENTER
        p.paragraph_format.first_line_indent = Cm(0)
        p.paragraph_format.line_spacing = 1.0
        add_inline(p, text, size=size, bold=True)
        _shade(cell._tc.get_or_add_tcPr(), HDR_FILL)
    for row in rows:
        cells = table.add_row().cells
        for i in range(ncols):
            val = row[i] if i < len(row) else ""
            cell = cells[i]
            cell.text = ""
            p = cell.paragraphs[0]
            p.alignment = WD_ALIGN_PARAGRAPH.LEFT
            p.paragraph_format.first_line_indent = Cm(0)
            p.paragraph_format.line_spacing = 1.0
            chunks = val.replace("<br>", "\n").split("\n")
            for j, chunk in enumerate(chunks):
                if j:
                    p.add_run().add_break()
                add_inline(p, chunk, size=size)
    if widths is None:
        widths = _guess_widths(ncols)
    for i, w in enumerate(widths):
        for row in table.rows:
            row.cells[i].width = Cm(w)
    _para(doc, "", size=6, after=0, indent=0, line=1.0)
    return table


def _guess_widths(ncols, total=16.5):
    if ncols == 2:
        return [3.6, total - 3.6]
    if ncols == 3:
        return [2.4, 7.0, total - 9.4]
    if ncols == 4:
        return [2.4, 5.4, 4.6, total - 12.4]
    return [total / ncols] * ncols


def split_row(line):
    s = line.strip()
    if s.startswith("|"):
        s = s[1:]
    if s.endswith("|"):
        s = s[:-1]
    cells, buf, in_code = [], "", False
    for ch in s:
        if ch == "`":
            in_code = not in_code
            buf += ch
        elif ch == "|" and not in_code:
            cells.append(buf.strip())
            buf = ""
        else:
            buf += ch
    cells.append(buf.strip())
    return cells


# ---------------------------------------------------------------------------
# Block renderer
# ---------------------------------------------------------------------------

def render_lines(doc, lines, ctx, base_dir=None, table_caption=None,
                 image_desc=None):
    """Render a chunk of Markdown body lines into the document."""
    i = 0
    pending_caption = table_caption
    pending_desc = image_desc
    while i < len(lines):
        raw = lines[i]
        s = raw.strip()
        if not s:
            i += 1
            continue

        if s.startswith("```"):
            i += 1
            buf = []
            while i < len(lines) and not lines[i].strip().startswith("```"):
                buf.append(lines[i])
                i += 1
            i += 1
            add_code_block(doc, "\n".join(buf))
            continue

        if s.startswith("|") and i + 1 < len(lines) and TABLE_SEP_RE.match(lines[i + 1]):
            headers = split_row(s)
            i += 2
            rows = []
            while i < len(lines) and lines[i].strip().startswith("|"):
                rows.append(split_row(lines[i]))
                i += 1
            add_md_table(doc, headers, rows, caption=pending_caption, ctx=ctx)
            pending_caption = None
            continue

        m = IMAGE_RE.match(s)
        if m:
            alt, rel = m.group(1), m.group(2)
            source = None
            j = i + 1
            while j < len(lines) and not lines[j].strip():
                j += 1
            if j < len(lines) and SOURCE_RE.match(lines[j].strip()):
                source = lines[j].strip().strip("*").strip()
                i = j + 1
            else:
                i += 1
            add_inline_figure(doc, base_dir / rel if base_dir else rel,
                              alt, source, ctx, base_dir, desc=pending_desc)
            pending_desc = None
            continue

        if s in ("---", "***", "___"):
            i += 1
            continue

        m = LIST_RE.match(raw)
        if m:
            add_bullet(doc, m.group(2).strip(), base_dir=base_dir,
                       level=len(m.group(1)) // 2)
            i += 1
            continue

        m = OL_RE.match(raw)
        if m:
            add_bullet(doc, f"{m.group(2)}. {m.group(3)}", base_dir=base_dir,
                       marker="", level=len(m.group(1)) // 2)
            i += 1
            continue

        m = HEADING_RE.match(s)
        if m:
            level = len(m.group(1))
            text = m.group(2).strip()
            if level <= 3:
                _heading(doc, level, text)
            else:
                _para(doc, text, size=12, bold=True, indent=0,
                      align=WD_ALIGN_PARAGRAPH.LEFT, before=6, after=2,
                      keep_next=True)
            i += 1
            continue

        buf = [s]
        i += 1
        while i < len(lines):
            nxt = lines[i].strip()
            if (not nxt or nxt.startswith(("|", "```", "!", "#", "- "))
                    or IMAGE_RE.match(nxt) or LIST_RE.match(lines[i])
                    or OL_RE.match(lines[i]) or nxt in ("---", "***", "___")):
                break
            buf.append(nxt)
            i += 1
        text = " ".join(buf)
        _para(doc, "", indent=1.0)
        add_inline(doc.paragraphs[-1], text, size=13, base_dir=base_dir)
    return ctx


def _heading(doc, level, text):
    style = {1: "Heading 1", 2: "Heading 2", 3: "Heading 3"}.get(level, "Heading 4")
    p = doc.add_paragraph(style=style)
    r = p.add_run(text)
    size = {1: 14, 2: 13, 3: 13}.get(level, 12)
    _set_font(r, size, bold=True, italic=(level == 3))
    return p


def add_description(doc, text, base_dir=None):
    """One-sentence explanation of what a figure shows, under its caption."""
    p = doc.add_paragraph()
    pf = p.paragraph_format
    pf.alignment = WD_ALIGN_PARAGRAPH.JUSTIFY
    pf.first_line_indent = Cm(0)
    pf.left_indent = Cm(0.5)
    pf.space_before = Pt(0)
    pf.space_after = Pt(2)
    pf.line_spacing = 1.0
    r = p.add_run("Mô tả: ")
    _set_font(r, 11, bold=True, italic=True, color=GRAY)
    add_inline(p, text, size=11, italic=True, color=GRAY, base_dir=base_dir)
    return p


def add_landscape_figure(doc, image_path, alt, source, ctx, base_dir=None,
                         max_w=25.5, max_h=14.2, desc=None):
    new_section(doc, landscape=True)
    add_picture_fitted(doc, image_path, max_w, max_h,
                       alt=f"{alt}. {desc}" if desc else alt)
    add_caption(doc, ctx.next_fig(), alt)
    if desc:
        add_description(doc, desc, base_dir=base_dir)
    if source:
        add_note(doc, source, base_dir=base_dir)
    new_section(doc, landscape=False)


def add_inline_figure(doc, image_path, alt, source, ctx, base_dir=None,
                      max_w=16.5, max_h=11.5, desc=None):
    """Ảnh đặt thẳng trong luồng văn bản.

    Dùng cho sequence diagram của từng use case: ảnh không còn chiếm trọn một
    trang ngang riêng, nhờ đó tiết kiệm khoảng một trang cho mỗi use case mà
    không phải cắt nội dung.
    """
    add_picture_fitted(doc, image_path, max_w, max_h,
                       alt=f"{alt}. {desc}" if desc else alt)
    add_caption(doc, ctx.next_fig(), alt)
    if desc:
        add_description(doc, desc, base_dir=base_dir)
    if source:
        add_note(doc, source, base_dir=base_dir)


# ---------------------------------------------------------------------------
# Spec parsing
# ---------------------------------------------------------------------------

def split_sections(lines):
    """Split on ``#``/``##`` only; deeper headings stay inside the body."""
    out, title, level, body = [], None, 0, []
    for line in lines:
        m = re.match(r"^(#{1,2})\s+(.*)$", line)
        if m:
            if title is not None:
                out.append((title, level, body))
            title, level, body = m.group(2).strip(), len(m.group(1)), []
        else:
            body.append(line)
    if title is not None:
        out.append((title, level, body))
    return out


def split_h3(lines):
    """Split a UC body on ``###`` subsection headings."""
    out, title, body = [], None, []
    for line in lines:
        m = re.match(r"^###\s+(.*)$", line)
        if m:
            if title is not None:
                out.append((title, body))
            title, body = m.group(1).strip(), []
        else:
            body.append(line)
    if title is not None:
        out.append((title, body))
    return out


def parse_specs(md_paths):
    blocks, preambles, notes = [], [], []
    for path in md_paths:
        path = Path(path)
        for title, level, body in split_sections(
                path.read_text(encoding="utf-8").splitlines()):
            if level == 1:
                continue
            m = UC_RE.match(f"## {title}")
            if m:
                blocks.append({
                    "id": m.group(1),
                    "name": m.group(2).strip(),
                    "body": body,
                    "src": path,
                })
                continue
            low = title.lower()
            if low.startswith("sơ đồ use case") or low.startswith("so do use case"):
                continue
            if low.startswith("ghi chú chung"):
                notes.append((title, body))
                continue
            preambles.append((title, body))
    return blocks, preambles, notes


# ---------------------------------------------------------------------------
# Figure descriptions
# ---------------------------------------------------------------------------

# Short, hand-written note on what each group diagram contains.
GROUP_NOTES = {
    "07": "Actor là khách vãng lai hoặc khách đã đăng nhập; toàn bộ use case chỉ đọc dữ liệu công khai.",
    "08": "Actor là ban tổ chức; luồng đi từ tạo nháp, gửi duyệt tới duyệt hoặc từ chối.",
    "09": "Actor là ban tổ chức; luồng thiết kế sơ đồ ghế và tạo phiên bản snapshot.",
    "10": "Actor là ban tổ chức; luồng tạo suất diễn, gán snapshot sơ đồ và tạo hạng vé.",
    "11": "Actor là người mua; luồng giữ chỗ, báo giá, tạo đơn và theo dõi trạng thái đơn.",
    "12": "Actor là người mua và hệ thống; luồng khởi tạo checkout, capture và xác minh webhook.",
    "13": "Actor là người mua vé; luồng xem ví vé và cấp mã QR thuộc sở hữu.",
    "14": "Actor là ban tổ chức; luồng tạo cổng soát vé và phân công nhân viên.",
    "15": "Actor là nhân viên soát vé; luồng quét QR và ghi nhận check-in trực tuyến.",
}


def _clean(value):
    value = html.unescape(value or "")
    return re.sub(r"\s+", " ", value.replace("&#10;", " ")).strip()


def _seq_facts(drawio_path):
    """Return (participants, message_count) read from a sequence .drawio file."""
    try:
        text = Path(drawio_path).read_text(encoding="utf-8")
    except OSError:
        return [], 0
    lanes = re.findall(
        r'<mxCell id="(lane-\d+)" value="([^"]*)"[^>]*style="([^"]*)"', text)
    lanes.sort(key=lambda t: int(t[0].split("-")[1]))
    participants = [_clean(v) for _, v, st in lanes if "lifeline" in st.lower()]
    messages = re.findall(r'<mxCell id="message-\d+" value="[^"]*"[^>]*edge="1"',
                          text)
    return participants, len(messages)


def describe_sequence(drawio_path, uc_name):
    """Build a factual one-sentence description from the .drawio source."""
    participants, count = _seq_facts(drawio_path)
    if not participants or count == 0:
        return None
    head = (f"Sơ đồ tuần tự của use case này gồm {count} thông điệp trao đổi "
            f"giữa {len(participants)} lifeline, trải từ “{participants[0]}” "
            f"tới “{participants[-1]}”.")
    shown = participants if len(participants) <= 6 else participants[:6]
    more = (f" và {len(participants) - 6} thành phần khác"
            if len(participants) > 6 else "")
    return (f"{head} Các thành phần tham gia: {', '.join(shown)}{more}. "
            f"Nội dung thông điệp bám theo “{uc_name}”.")


def describe_group(code, name, ids):
    note = GROUP_NOTES.get(code, "")
    return (f"Sơ đồ use case nhóm {code} ({name}) với {len(ids)} use case được "
            f"chọn: {', '.join(ids)}. {note}".strip())


# ---------------------------------------------------------------------------
# Chapter entry point
# ---------------------------------------------------------------------------

def render_usecase_chapter(doc, md_paths, docx_dir, fig_no=0, tbl_no=0,
                           chapter=4):
    """Render every catalog UC, grouped, each under its group diagram."""
    global _DOCX_DIR
    _DOCX_DIR = Path(docx_dir)

    ctx = Ctx(fig_no, tbl_no, chapter)
    ctx.docx_dir = str(docx_dir)
    ctx.diagrams_dir = str(Path(docx_dir) / "diagrams")
    blocks, preambles, notes = parse_specs(md_paths)

    by_group = {}
    for b in blocks:
        by_group.setdefault(b["id"][2:4], []).append(b)

    order = [b["id"] for b in blocks]
    figures_dir = Path(docx_dir) / "datn" / "usecases"

    section_no = 1

    if preambles:
        _heading(doc, 2, f"{chapter}.{section_no} Phạm vi, nguồn và cách đọc")
        for title, body in preambles:
            _heading(doc, 3, title)
            render_lines(doc, body, ctx, base_dir=Path(docx_dir))
        section_no += 1

    for code, name, diagram in GROUPS:
        items = by_group.get(code, [])
        if not items:
            continue
        _heading(doc, 2, f"{chapter}.{section_no} Nhóm {code} — {name}")
        section_no += 1
        _para(doc, f"Nhóm {code} gồm {len(items)} use case được chọn trong catalog "
                   f"đã duyệt. Sơ đồ use case của nhóm đặt trên trang ngang bên dưới và hiển thị "
                   f"toàn bộ use case của nhóm; sau đó là đặc tả và sequence diagram riêng của "
                   f"từng use case được nêu ở mục 4.0.",
              indent=1.0)
        add_landscape_figure(
            doc, figures_dir / diagram,
            f"Use case diagram nhóm {code} — {name}",
            f"Nguồn: docs/diagrams/usecase/uc-full-he-thong.drawio — trang "
            f"{code}.1 trong 42 trang.",
            ctx, figures_dir,
            desc=describe_group(code, name, [b["id"] for b in items]))
        for b in items:
            render_uc(doc, b, ctx)

    if notes:
        _heading(doc, 2, f"{chapter}.{section_no} Ghi chú chung và các điểm cần xác nhận")
        for _, body in notes:
            render_lines(doc, body, ctx, base_dir=Path(docx_dir))

    return {"fig": ctx.fig_no, "tbl": ctx.tbl_no,
            "uc": len(blocks), "order": order}


def render_uc(doc, block, ctx):
    _heading(doc, 3, f"{block['id']} — {block['name']}")
    base = block["src"].parent
    seq_drawio = (Path(ctx.diagrams_dir) / "sequence" / "by-usecase"
                  / f"seq-{block['id']}.drawio")
    for title, body in split_h3(block["body"]):
        if not title:
            render_lines(doc, body, ctx, base_dir=base)
            continue
        _heading(doc, 4, title)
        caption = None
        if title[:2] in ("1.", "2.") and "Đặc tả" in title:
            caption = f"Đặc tả use case {block['id']}"
        desc = None
        if title.startswith("3."):
            # Nếu mục 3 đã có đoạn văn mô tả tự viết thì không thêm mô tả máy sinh
            # (tránh lặp hai đoạn mô tả cho cùng một hình).
            prose = [ln for ln in body
                     if ln.strip() and not IMAGE_RE.match(ln.strip())
                     and not SOURCE_RE.match(ln.strip())]
            if not prose:
                desc = describe_sequence(seq_drawio, block["name"])
        render_lines(doc, body, ctx, base_dir=base, table_caption=caption,
                     image_desc=desc)