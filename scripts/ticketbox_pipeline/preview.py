"""Offline, portable review of a validated Ticketbox batch."""
import base64
import hashlib
import re
from datetime import timedelta, timezone
from html import escape

from .p4_api import ImportFailure, require
from .p4_contracts import check_time, instant
from .validation import HERE

VN = timezone(timedelta(hours=7))
MODES = {"generalAdmission": "Vào cửa tự do", "mappedGA": "Theo khu", "mappedSeat": "Ghế đánh số"}
REASONS = {"capacity_unverified": "Sức chứa chưa xác nhận", "map_unverified": "Sơ đồ chưa xác nhận",
           "draft_only": "Chỉ tạo nháp", "proposal": "Sơ đồ đề xuất"}


def date(value):
    return instant(value).astimezone(VN).strftime("%d/%m/%Y · %H:%M")


def poster(workspace, asset):
    mime = asset.get("mimeType")
    if mime not in ("image/png", "image/jpeg", "image/webp"):
        return '<span class="poster">Thiếu ảnh</span>'
    path = (workspace / asset["localPath"]).resolve()
    require(path.is_relative_to(workspace.resolve()), "Invalid poster path")
    data = path.read_bytes()
    require(hashlib.sha256(data).hexdigest() == asset["sha256"], "Poster changed after validation")
    encoded = base64.b64encode(data).decode("ascii")
    return f'<img class="poster" alt="" loading="lazy" src="data:{mime};base64,{encoded}">'


def diagram(layout):
    if layout is None:
        return "<p>Chưa có sơ đồ đề xuất cho suất này.</p>"
    shapes, legend, xs, ys = [], [], [], []
    for i, section in enumerate(layout["mapRequest"]["sections"], 1):
        points = [float(n) for n in section["points"]]
        require(len(points) >= 6 and len(points) % 2 == 0, "Invalid preview polygon")
        x, y = points[::2], points[1::2]
        xs.extend(x)
        ys.extend(y)
        color = section.get("color", "")
        if not re.fullmatch(r"#[0-9a-fA-F]{6}", color):
            color = "#196753"
        name = escape(section["name"])
        seats = [s for row in section["rows"] for s in row["seats"] if s["isActive"]]
        count = len(seats) if section["type"] == 1 else section["gaCapacity"]
        legend.append(f'<li><b style="border-color:{color}">{i}</b> {name} · {escape(str(count))}</li>')
        coords = " ".join(map(str, points))
        shapes.append(f'<polygon points="{coords}" fill="{color}" fill-opacity=".15" '
                      f'stroke="{color}" stroke-width="2"><title>{name}</title></polygon>')
        for seat in seats:
            shapes.append(f'<circle cx="{float(seat["positionX"])}" cy="{float(seat["positionY"])}" '
                          f'r="7" fill="{color}"/>')
        cy = min(y) + 14 if seats else (min(y) + max(y)) / 2
        shapes.append(f'<text x="{(min(x)+max(x))/2}" y="{cy}" dy=".33em">{i}</text>')
    box = f"{min(xs)-6} {min(ys)-6} {max(xs)-min(xs)+12} {max(ys)-min(ys)+12}"
    return (f'<figure><svg viewBox="{box}" aria-label="Sơ đồ các khu" role="img">'
            f'{"".join(shapes)}</svg><figcaption><ul>{"".join(legend)}</ul></figcaption></figure>')


def show_details(show, layout, first):
    rows = []
    for ticket in show["tickets"]:
        vnd = f'{int(ticket["sourcePriceVnd"]):,}'.replace(",", ".")
        rows.append(f"""<tr><th scope="row">{escape(ticket['name'])}</th>
<td>{vnd}</td><td>{escape(ticket['price'])}</td><td>{ticket['capacity']}</td></tr>""")
    return f"""<details class="show" {"open" if first else ""}>
<summary>{date(show["startAt"])} – {date(show["endAt"])} · {len(rows)} hạng vé</summary>
<div class="plan"><div><table><caption>Giá và sức chứa theo hạng vé</caption>
<thead><tr><th scope="col">Hạng vé</th><th scope="col">VND</th><th scope="col">USD</th>
<th scope="col">Sức chứa</th></tr></thead><tbody>{"".join(rows)}</tbody></table></div>
{diagram(layout)}</div></details>"""


def render(bundle, report, workspace, proposals, crawl_complete=None):
    assets = {a["assetKey"]: a for a in bundle["assets"]}
    venues = {v["venueClientId"]: v for v in bundle["venues"]}
    layouts = {m["showClientId"]: m for m in bundle["showMaps"]}
    drafts = {s["clientId"]: (e["sourceId"], e["clientId"], s["sourceKey"])
              for e in bundle["events"] if e["draftOnly"] for s in e["shows"]}
    for proposal in proposals:
        sid = proposal["showClientId"]
        require(sid not in layouts and drafts.get(sid) == (proposal["eventSourceId"],
                proposal["eventClientId"], proposal["showSourceKey"]), "Proposal does not match draft")
        layouts[sid] = proposal
    review = {item["sourceId"]: item["reasons"] for item in report["needsReview"]}
    blocked = any(b.get("code") != "catalog_media_upload_pending" for b in report["blockers"])
    cards = []
    for event in bundle["events"]:
        source = event["sourceId"]
        venue = venues[event["venueClientId"]]
        warnings = [REASONS[r] for r in review.get(source, [])]
        if blocked:
            warnings.append("Còn lỗi chặn nhập dữ liệu")
        try:
            check_time(event)
        except ImportFailure:
            warnings.append("Có suất đã kết thúc hoặc hết hạn bán")
        status = "draft" if event["draftOnly"] else "review" if warnings else "eligible"
        label = {"draft": "Chỉ tạo nháp", "review": "Cần duyệt", "eligible": "Đạt kiểm tra offline"}[status]
        mode = MODES.get(event.get("mapMode"), "Khác")
        shows = "".join(show_details(s, layouts.get(s["clientId"]), i == 0)
                        for i, s in enumerate(event["shows"]))
        cards.append(f"""<details class="event" data-status="{status}">
<summary>{poster(workspace, assets[event["bannerAssetKey"]])}
<span class="title"><small>#{escape(source)} · {escape(", ".join(event["categorySlugs"]))}</small>
<strong>{escape(event["title"])}</strong><span>{escape(event["organizerName"])}</span></span>
<span class="meta">{mode}<small>{len(event["shows"])} suất diễn</small></span>
<span class="badge">{label}</span></summary>
<section aria-label="Thông tin suất diễn"><p><b>{escape(venue["name"])}</b> · {escape(venue["addressDetail"])}</p>
<p>Đơn vị nhận bản nhập · {escape(event["targetOrganizerKey"])}</p>
<p class="warning">{" · ".join(warnings)}</p>{shows}</section></details>""")
    totals = report["summary"]
    warning = ('<p class="warning">Nguồn thu thập chưa đầy đủ. Chỉ xét các sự kiện đã chọn.</p>'
               if crawl_complete is False else "")
    metrics = [(totals["events"], "Sự kiện"), (totals["shows"], "Suất diễn"),
               (totals["tickets"], "Hạng vé"), (totals["expectedBuckets"], "Bucket dự kiến"),
               (totals["expectedUnits"], "Ghế dự kiến"), (len(review), "Cần duyệt (gồm nháp)")]
    stats = "".join(f"<div><dt>{label}</dt><dd>{count}</dd></div>" for count, label in metrics)
    style = (HERE / "preview.css").read_text(encoding="utf8")
    script = (HERE / "preview.js").read_text(encoding="utf8")
    signature = base64.b64encode(hashlib.sha256(script.encode()).digest()).decode()
    return f"""<!doctype html>
<html lang="vi"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; script-src 'sha256-{signature}'; base-uri 'none'; form-action 'none'">
<title>Ticketbox · Kiểm tra đợt nhập</title><style>{style}</style></head>
<body><main><header><b>TICKETBOX &nbsp; / &nbsp; KIỂM TRA DỮ LIỆU</b>
<code>{escape(bundle['datasetId'])}</code></header>
<h1>Xem trước đợt nhập</h1>
<p>Dữ liệu ngày {date(bundle["asOf"])} (UTC+7). Chưa đối soát tồn kho trên máy chủ.</p>{warning}
<dl>{stats}</dl>
<div class="filters"><input type="search" aria-label="Tìm sự kiện" placeholder="Tìm theo tên, mã sự kiện hoặc đơn vị…">
<select aria-label="Trạng thái"><option value="">Tất cả trạng thái</option>
<option value="review">Cần duyệt</option><option value="draft">Chỉ tạo nháp</option>
<option value="eligible">Đạt kiểm tra offline</option></select>
<output>{len(cards)} sự kiện</output></div>
{"".join(cards)}</main><script>{script}</script></body></html>"""
