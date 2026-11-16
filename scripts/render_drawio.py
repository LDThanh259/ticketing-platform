# -*- coding: utf-8 -*-
"""
Render mot page cua file .drawio ra PNG bang matplotlib.

Ly do: draw.io Desktop CLI crash trong moi truong nay (exit -36861), nen
ta doc truc tiep XML khong nen cua .drawio va ve lai bang matplotlib.
Chi DOC file goc, khong ghi de vao .drawio.

Cach dung:
    python scripts/render_drawio.py <file.drawio> <out.png> [page_index]
    python scripts/render_drawio.py --list <file.drawio>
"""

import html
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, Polygon, Ellipse, FancyArrowPatch

DEFAULTS = {
    "rounded": False,
    "fillColor": "#FFFFFF",
    "strokeColor": "#000000",
    "fontColor": "#000000",
    "fontSize": 12.0,
    "fontStyle": 0,
    "dashed": False,
    "shape": "rect",
}

NAMED = {
    "none": "none", "white": "#FFFFFF", "black": "#000000",
    "red": "#FF0000", "green": "#00AA00", "blue": "#0000FF",
    "gray": "#808080", "grey": "#808080", "yellow": "#FFFF00",
    "orange": "#FFA500", "purple": "#800080",
}


def parse_style(style):
    out = dict(DEFAULTS)
    if not style:
        return out
    for part in style.split(";"):
        if not part or "=" not in part:
            if part == "rounded=1" or part == "rounded":
                out["rounded"] = True
            continue
        k, v = part.split("=", 1)
        k, v = k.strip(), v.strip()
        if k in ("fillColor", "strokeColor", "fontColor"):
            out[k] = NAMED.get(v.lower(), v) if not v.startswith("#") else v
        elif k == "fontSize":
            try:
                out[k] = float(v)
            except ValueError:
                pass
        elif k == "fontStyle":
            try:
                out[k] = int(v)
            except ValueError:
                pass
        elif k == "dashed":
            out[k] = v in ("1", "true")
        elif k == "shape":
            out[k] = v
    return out


def clean_text(value):
    if not value:
        return ""
    v = value.replace("<br>", "\n").replace("<br/>", "\n").replace("<br />", "\n")
    v = re.sub(r"<div[^>]*>", "\n", v)
    v = re.sub(r"</div>", "", v)
    v = re.sub(r"<[^>]+>", "", v)
    v = html.unescape(v)
    v = v.replace("\u00a0", " ")
    v = re.sub(r"[ \t]+", " ", v)
    v = re.sub(r"\n{2,}", "\n", v)
    return v.strip()


def load_model(path):
    tree = ET.parse(path)
    root = tree.getroot()
    diagrams = root.findall(".//diagram")
    return diagrams


def page_cells(diagram):
    model = diagram.find("mxGraphModel")
    if model is None:
        raise ValueError("page has no mxGraphModel")
    attrs = model.attrib
    cells = []
    for c in model.findall(".//mxCell"):
        cells.append(c)
    return attrs, cells


def build_geometry(cells):
    """Resolve absolute x/y for vertices (parents may be containers)."""
    raw = {}
    order = []
    for c in cells:
        cid = c.get("id")
        if cid is None:
            continue
        geo = c.find("mxGeometry")
        rec = {
            "id": cid,
            "parent": c.get("parent") or "1",
            "vertex": c.get("vertex") == "1",
            "edge": c.get("edge") == "1",
            "source": c.get("source"),
            "target": c.get("target"),
            "value": clean_text(c.get("value")),
            "style": parse_style(c.get("style")),
            "x": float(geo.get("x", 0) or 0) if geo is not None else 0.0,
            "y": float(geo.get("y", 0) or 0) if geo is not None else 0.0,
            "w": float(geo.get("width", 0) or 0) if geo is not None else 0.0,
            "h": float(geo.get("height", 0) or 0) if geo is not None else 0.0,
            "points": [],
        }
        if geo is not None:
            for pt in geo.findall("mxPoint"):
                if pt.get("as") in ("sourcePoint", "targetPoint", "waypoint"):
                    rec["points"].append(
                        (pt.get("as"),
                         float(pt.get("x", 0) or 0),
                         float(pt.get("y", 0) or 0))
                    )
        raw[cid] = rec
        order.append(cid)

    def abs_xy(cid, depth=0):
        rec = raw[cid]
        ax, ay = rec["x"], rec["y"]
        pid = rec["parent"]
        if pid in raw and raw[pid]["vertex"] and depth < 8:
            px, py = abs_xy(pid, depth + 1)
            return px + ax, py + ay
        return ax, ay

    for cid in order:
        if raw[cid]["vertex"]:
            raw[cid]["ax"], raw[cid]["ay"] = abs_xy(cid)
        else:
            raw[cid]["ax"], raw[cid]["ay"] = 0.0, 0.0
    return raw


def render(page_index=0, out_path=None, diagram_path=None, dpi=150, max_width_in=None):
    diagrams = load_model(diagram_path)
    diagram = diagrams[page_index]
    attrs, cells = page_cells(diagram)
    pw = float(attrs.get("pageWidth", 1600))
    ph = float(attrs.get("pageHeight", 1200))
    raw = build_geometry(cells)

    width_in = max_width_in or pw / 100.0
    height_in = width_in * ph / pw
    fig, ax = plt.subplots(figsize=(width_in, height_in))
    ax.set_xlim(0, pw)
    ax.set_ylim(ph, 0)  # draw.io y grows downward
    ax.axis("off")
    fig.patch.set_facecolor(attrs.get("background", "#FFFFFF"))

    # containers first
    verts = [r for r in raw.values() if r["vertex"] and r["id"] not in ("0", "1")]

    for r in verts:
        st = r["style"]
        x, y, w, h = r["ax"], r["ay"], r["w"], r["h"]
        if w <= 0 or h <= 0:
            continue
        fc = st["fillColor"]
        ec = st["strokeColor"]
        if fc == "none":
            fc = "none"
        ls = (0, (4, 3)) if st["dashed"] else "-"
        shape = st["shape"]
        if shape == "ellipse":
            ax.add_patch(Ellipse((x + w / 2, y + h / 2), w, h,
                                 facecolor=fc, edgecolor=ec, linewidth=0.8, linestyle=ls))
        elif shape == "rhombus":
            ax.add_patch(Polygon([(x + w / 2, y), (x + w, y + h / 2),
                                  (x + w / 2, y + h), (x, y + h / 2)],
                                 closed=True, facecolor=fc, edgecolor=ec, linewidth=0.8))
        elif "swimlane" in shape or st["rounded"] or "collapsible" in shape:
            ax.add_patch(FancyBboxPatch((x, y), w, h,
                                        boxstyle="round,pad=0,rounding_size=%.2f" % min(w, h) * 0.12,
                                        facecolor=fc, edgecolor=ec, linewidth=0.8, linestyle=ls))
        else:
            ax.add_patch(plt.Rectangle((x, y), w, h, facecolor=fc, edgecolor=ec,
                                       linewidth=0.8, linestyle=ls))

        if r["value"]:
            fs = st["fontSize"] * (width_in * 72.0 / pw)
            weight = "bold" if (st["fontStyle"] & 1) else "normal"
            style = "italic" if (st["fontStyle"] & 2) else "normal"
            ax.text(x + w / 2, y + h / 2, r["value"], ha="center", va="center",
                    fontsize=max(fs, 1.0), color=st["fontColor"],
                    fontweight=weight, fontstyle=style, wrap=True,
                    linespacing=1.15)

    # edges
    for r in raw.values():
        if not r["edge"]:
            continue
        src = raw.get(r["source"])
        tgt = raw.get(r["target"])
        pts = []
        if src and src["vertex"]:
            pts.append((src["ax"] + src["w"] / 2, src["ay"] + src["h"] / 2))
        if tgt and tgt["vertex"]:
            pts.append((tgt["ax"] + tgt["w"] / 2, tgt["ay"] + tgt["h"] / 2))
        for kind, px, py in r["points"]:
            if kind == "waypoint":
                pts.append((px, py))
        if len(pts) < 2:
            continue
        color = r["style"]["strokeColor"]
        if color == "none":
            color = "#888888"
        ls = (0, (4, 3)) if r["style"]["dashed"] else "-"
        for i in range(len(pts) - 1):
            x1, y1 = pts[i]
            x2, y2 = pts[i + 1]
            last = i == len(pts) - 2
            ax.add_patch(FancyArrowPatch(
                (x1, y1), (x2, y2), arrowstyle="-|>" if last else "-",
                mutation_scale=9, linewidth=0.7, color=color, linestyle=ls,
                shrinkA=2, shrinkB=2))
        if r["value"]:
            mx = sum(p[0] for p in pts) / len(pts)
            my = sum(p[1] for p in pts) / len(pts)
            fs = r["style"]["fontSize"] * (width_in * 72.0 / pw)
            ax.text(mx, my, r["value"], ha="center", va="center",
                    fontsize=max(fs * 0.85, 1.0), color=r["style"]["fontColor"],
                    bbox=dict(facecolor="white", edgecolor="none", pad=0.5))

    fig.subplots_adjust(0, 0, 1, 1)
    if out_path:
        fig.savefig(out_path, dpi=dpi, facecolor=fig.get_facecolor())
    plt.close(fig)
    return out_path, pw, ph


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return
    if args[0] == "--list":
        path = args[1]
        for i, d in enumerate(load_model(path)):
            m = d.find("mxGraphModel")
            print(i, d.get("name"), m.get("pageWidth") if m is not None else "?",
                  m.get("pageHeight") if m is not None else "?")
        return
    src, out = args[0], args[1]
    idx = int(args[2]) if len(args) > 2 else 0
    outp, pw, ph = render(idx, out, src)
    print("rendered:", outp, "page: %.0fx%.0f" % (pw, ph))


if __name__ == "__main__":
    main()