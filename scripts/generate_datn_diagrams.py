# -*- coding: utf-8 -*-
"""
Sinh 2 file .drawio tong quan gon cho bao cao DATN:
  - docs/datn/diagrams/class-overview.drawio  (so do lop nghiep vu)
  - docs/datn/diagrams/erd-overview.drawio    (mo hinh du lieu tong quat)

Cac lop/bang duoc lay tu docs/diagrams/class/README.md,
docs/00-tong-quan/schema-du-lieu-production.md va production/backend/src.
File .drawio la nguon chinh sua duoc; render sang PNG bang scripts/render_drawio.py.
"""

from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "docs" / "datn" / "diagrams"
OUT_DIR.mkdir(parents=True, exist_ok=True)

BLUE = "#DCE9F7"
GREEN = "#DDF0E3"
ORANGE = "#FBE6D2"
GREY = "#ECECEC"
PURPLE = "#E8E0F5"


def esc(s):
    return (s.replace("&", "&amp;").replace("<", "&lt;")
             .replace(">", "&gt;").replace('"', "&quot;"))


class Page:
    def __init__(self, width, height):
        self.w, self.h = width, height
        self.cells = []

    def box(self, cid, x, y, w, h, value, fill=BLUE, font=22, stroke="#44546A"):
        style = ("rounded=0;whiteSpace=wrap;html=0;fillColor=%s;strokeColor=%s;"
                 "fontColor=#1F1F1F;fontSize=%d;verticalAlign=middle;align=center;"
                 % (fill, stroke, font))
        self.cells.append(
            '        <mxCell id="%s" value="%s" style="%s" vertex="1" parent="1">\n'
            '          <mxGeometry x="%d" y="%d" width="%d" height="%d" as="geometry" />\n'
            '        </mxCell>' % (cid, esc(value), style, x, y, w, h))

    def edge(self, cid, src, tgt, label="", font=16):
        style = ("edgeStyle=orthogonalEdgeStyle;rounded=0;html=0;endArrow=block;"
                 "endFill=1;strokeColor=#44546A;fontColor=#1F3864;fontSize=%d;"
                 % font)
        self.cells.append(
            '        <mxCell id="%s" value="%s" style="%s" edge="1" parent="1" '
            'source="%s" target="%s">\n'
            '          <mxGeometry relative="1" as="geometry" />\n'
            '        </mxCell>' % (cid, esc(label), style, src, tgt))

    def xml(self, name):
        return (
            '<mxfile host="app.diagrams.net" version="24.7.17" compressed="false">\n'
            '  <diagram id="%s" name="%s">\n'
            '    <mxGraphModel dx="1400" dy="900" grid="1" gridSize="10" page="1" '
            'pageScale="1" pageWidth="%d" pageHeight="%d" background="#FFFFFF">\n'
            '      <root>\n'
            '        <mxCell id="0" />\n'
            '        <mxCell id="1" parent="0" />\n'
            '%s\n'
            '      </root>\n'
            '    </mxGraphModel>\n'
            '  </diagram>\n'
            '</mxfile>\n' % (name.replace(" ", "-"), esc(name), self.w, self.h,
                             "\n".join(self.cells)))


# ---------------------------------------------------------------------------
# So do lop
# ---------------------------------------------------------------------------

def class_diagram():
    p = Page(1500, 830)

    cols = [
        ("Catalog", 30, GREEN, [
            ("c_venue", "«class»&#xa;Venue&#xa;Id, Name, Address"),
            ("c_event", "«class»&#xa;Event&#xa;Id, Title, Status"),
            ("c_show", "«class»&#xa;Show&#xa;Id, EventId, StartsAt"),
            ("c_ttype", "«class»&#xa;TicketType&#xa;Id, ShowId, Price, Quantity"),
        ]),
        ("MapDefinition", 320, GREY, [
            ("c_section", "«class»&#xa;Section&#xa;Id, VenueId, Name"),
            ("c_row", "«class»&#xa;Row&#xa;Id, SectionId, Name"),
            ("c_seat", "«class»&#xa;SeatDefinition&#xa;Id, RowId, Number"),
        ]),
        ("Inventory · Booking", 610, PURPLE, [
            ("c_unit", "«class»&#xa;InventoryUnit&#xa;Id, BucketId, State"),
            ("c_hold", "«class»&#xa;Hold&#xa;Id, ShowId, ExpiresAt, Status"),
            ("c_holditem", "«class»&#xa;HoldItem&#xa;Id, HoldId, Quantity"),
            ("c_order", "«class»&#xa;Order&#xa;Id, HoldId, Status, AmountMinor"),
            ("c_orderitem", "«class»&#xa;OrderItem&#xa;Id, OrderId, TicketTypeId"),
        ]),
        ("Payment · Ticketing", 900, ORANGE, [
            ("c_pay", "«class»&#xa;PaymentAttempt&#xa;Id, OrderId, Provider, Status"),
            ("c_ticket", "«class»&#xa;Ticket&#xa;Id, OrderItemId, Status, TokenVersion"),
        ]),
        ("Admission · Identity", 1190, BLUE, [
            ("c_gate", "«class»&#xa;Gate&#xa;Id, EventId, Name"),
            ("c_checkin", "«class»&#xa;CheckIn&#xa;Id, TicketId, GateId"),
            ("c_user", "«class»&#xa;User&#xa;Id, Email, Status"),
            ("c_org", "«class»&#xa;Organization&#xa;Id, Name"),
        ]),
    ]

    y = 60
    for title, x, fill, items in cols:
        p.box("hdr_%d" % x, x, 20, 250, 30, title, fill=fill, font=18)
        yy = 60
        for cid, label in items:
            p.box(cid, x, yy, 250, 96, label, fill=fill)
            yy += 96 + 34

    E = [
        ("e1", "c_venue", "c_show", "1 : N"),
        ("e2", "c_event", "c_show", "1 : N"),
        ("e3", "c_show", "c_ttype", "1 : N"),
        ("e4", "c_venue", "c_section", "1 : N"),
        ("e5", "c_section", "c_row", "1 : N"),
        ("e6", "c_row", "c_seat", "1 : N"),
        ("e7", "c_show", "c_hold", "1 : N"),
        ("e8", "c_hold", "c_holditem", "1 : N"),
        ("e9", "c_hold", "c_order", "1 : 1"),
        ("e10", "c_order", "c_orderitem", "1 : N"),
        ("e11", "c_unit", "c_holditem", "1 : N"),
        ("e12", "c_order", "c_pay", "1 : N"),
        ("e13", "c_orderitem", "c_ticket", "1 : N"),
        ("e14", "c_ttype", "c_orderitem", "1 : N"),
        ("e15", "c_ticket", "c_checkin", "1 : N"),
        ("e16", "c_gate", "c_checkin", "1 : N"),
        ("e17", "c_user", "c_order", "1 : N"),
        ("e18", "c_org", "c_user", "1 : N"),
    ]
    for cid, s, t, lab in E:
        p.edge(cid, s, t, lab)

    out = OUT_DIR / "class-overview.drawio"
    out.write_text(p.xml("DATN class overview"), encoding="utf-8")
    return out


# ---------------------------------------------------------------------------
# ERD tong quat
# ---------------------------------------------------------------------------

def erd_diagram():
    p = Page(1560, 900)

    def entity(cid, x, y, title, tables, fill):
        lines = "&#xa;".join(tables)
        p.box(cid, x, y, 250, 60 + 26 * len(tables),
              "%s&#xa;%s" % (title, lines), fill=fill, font=17)

    entity("d_booking", 620, 330, "Booking", ["orders", "order_items", "holds", "hold_items"], PURPLE)
    entity("d_catalog", 30, 40, "Catalog", ["events", "shows", "venues", "ticket_types"], GREEN)
    entity("d_map", 30, 360, "MapDefinition", ["sections", "rows", "seat_definitions", "map_versions"], GREEN)
    entity("d_inv", 30, 680, "Inventory", ["inventory_units", "inventory_buckets", "inventory_bucket_holds"], GREEN)
    entity("d_pay", 1280, 330, "Payment", ["payment_attempts", "provider_fee_records", "payment_exceptions"], ORANGE)
    entity("d_tick", 1280, 40, "Ticketing", ["tickets", "ticket_qr_issue_audits", "ticket_issuance_failures"], ORANGE)
    entity("d_adm", 1280, 680, "Admission", ["check_ins", "scan_attempts", "gates", "check_in_assignments"], ORANGE)
    entity("d_id", 620, 40, "Identity + Auth", ["users", "sessions", "roles", "permissions", "audit_logs", "openiddict_*"], GREY)
    entity("d_media", 620, 680, "Media · Notification", ["media_assets", "media_variants", "notifications", "templates"], GREY)

    E = [
        ("r1", "d_catalog", "d_booking", "1 : N"),
        ("r2", "d_map", "d_booking", "1 : N"),
        ("r3", "d_inv", "d_booking", "1 : N"),
        ("r4", "d_booking", "d_pay", "1 : N"),
        ("r5", "d_booking", "d_tick", "1 : N"),
        ("r6", "d_tick", "d_adm", "1 : N"),
        ("r7", "d_id", "d_booking", "1 : N"),
        ("r8", "d_media", "d_tick", "1 : N"),
    ]
    for cid, s, t, lab in E:
        p.edge(cid, s, t, lab)

    out = OUT_DIR / "erd-overview.drawio"
    out.write_text(p.xml("DATN ERD overview"), encoding="utf-8")
    return out


if __name__ == "__main__":
    for f in (class_diagram(), erd_diagram()):
        print("wrote:", f)