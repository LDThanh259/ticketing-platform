#!/usr/bin/env python
"""Sinh số liệu DB và ảnh ERD cho báo cáo ĐATN từ PostgreSQL trong Docker.

Nguồn dữ liệu là schema thật của container ``ticketing-postgres`` (postgres:16-alpine,
database ``ticketing_dev``), không phải bản thiết kế trên giấy. Vì vậy các bảng, cột,
khoá và ràng buộc trong báo cáo phản ánh đúng cơ sở dữ liệu đã triển khai.

Đầu ra:
  docs/datn/data/db-schema.json          toàn bộ schema (bảng, cột, PK, FK)
  docs/datn/figures/fig-3-4-erd-*.png    ảnh ERD tổng quan + theo từng module

Yêu cầu: Docker Desktop đang chạy, container ``ticketing-postgres`` ở trạng thái
healthy, Python có matplotlib.

Cách dùng:
    python scripts/gen_db_erd.py                 # đọc từ Docker rồi sinh file
    python scripts/gen_db_erd.py --offline       # chỉ sinh ảnh từ json đã có
"""
from __future__ import annotations

import argparse
import collections
import json
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DATA = ROOT / "docs" / "datn" / "data"
FIG = ROOT / "docs" / "datn" / "figures"

CONTAINER = "ticketing-postgres"
PGUSER = "postgres"
PGDB = "ticketing_dev"

# Bảng kỹ thuật không thuộc phạm vi mô tả nghiệp vụ.
SKIP_TABLES = {"__EFMigrationsHistory"}

# Ánh xạ bảng -> module. Quy ước: schema ``identity``/``auth`` giữ nguyên tên module,
# schema ``public`` phân theo tiền tố tên bảng.
MODULES = [
    "Identity", "Auth", "Catalog", "MapDefinition", "Inventory", "Booking",
    "Payment", "Ticketing", "Admission", "Media", "Notification", "Infrastructure",
]

_PREFIX_RULES = [
    ("Notification", ("notification", "userdevicetoken", "usernotificationpreference")),
    ("Media", ("media_",)),
    ("MapDefinition", ("map_",)),
    ("Inventory", ("inventory_",)),
    ("Admission", ("check_in", "offline_", "gate", "scan_attempt")),
    ("Ticketing", ("ticket",)),
    ("Payment", ("payment_", "provider_fee", "fee_polic")),
]

_EXACT_RULES = {
    "Booking": ("holds", "hold_items", "orders", "order_items",
                "order_item_seat_allocations", "booking_idempotency_records"),
    "Catalog": ("events", "event_drafts", "event_categories",
                "event_category_assignments", "venues"),
    "Admission": ("gates", "scan_attempts"),
}


def module_of(schema: str, table: str) -> str:
    if schema == "identity":
        return "Identity"
    if schema == "auth":
        return "Auth"
    name = table.lower()
    for mod, names in _EXACT_RULES.items():
        if name in names:
            return mod
    for mod, prefixes in _PREFIX_RULES:
        if name.startswith(prefixes):
            return mod
    return "Infrastructure"


def _psql(sql: str) -> list[list[str]]:
    proc = subprocess.run(
        ["docker", "exec", CONTAINER, "psql", "-U", PGUSER, "-d", PGDB,
         "-t", "-A", "-F", "\t", "-c", sql],
        capture_output=True, text=True, encoding="utf-8")
    if proc.returncode != 0:
        raise SystemExit(
            "Không đọc được schema từ container %s: %s\n"
            "Kiểm tra Docker Desktop và container ticketing-postgres."
            % (CONTAINER, proc.stderr.strip()))
    return [line.split("\t") for line in proc.stdout.strip().split("\n") if line.strip()]


def dump_schema() -> dict:
    tables = _psql(
        "select table_schema, table_name from information_schema.tables "
        "where table_type='BASE TABLE' and table_schema not in "
        "('pg_catalog','information_schema') order by 1,2;")

    cols = _psql(
        "select table_schema, table_name, column_name, data_type, is_nullable, "
        "coalesce(character_maximum_length, 0) from information_schema.columns "
        "where table_schema not in ('pg_catalog','information_schema') "
        "order by 1,2, ordinal_position;")

    pks = _psql(
        "select n.nspname, c.relname, a.attname from pg_index i "
        "join pg_class c on c.oid = i.indrelid "
        "join pg_namespace n on n.oid = c.relnamespace "
        "join pg_attribute a on a.attrelid = c.oid and a.attnum = any(i.indkey) "
        "where i.indisprimary and n.nspname not in ('pg_catalog','information_schema');")

    fks = _psql(
        "select ns.nspname, cl.relname, att.attname, nf.nspname, cf.relname, af.attname "
        "from pg_constraint con "
        "join pg_class cl on cl.oid = con.conrelid "
        "join pg_namespace ns on ns.oid = cl.relnamespace "
        "join pg_class cf on cf.oid = con.confrelid "
        "join pg_namespace nf on nf.oid = cf.relnamespace "
        "join unnest(con.conkey) with ordinality k(attnum, ord) on true "
        "join pg_attribute att on att.attrelid = con.conrelid and att.attnum = k.attnum "
        "join unnest(con.confkey) with ordinality k2(attnum, ord) on k2.ord = k.ord "
        "join pg_attribute af on af.attrelid = con.confrelid and af.attnum = k2.attnum "
        "where con.contype='f' and ns.nspname not in ('pg_catalog','information_schema');")

    columns: dict[str, list[dict]] = {}
    for schema, table, col, dtype, nullable, length in cols:
        if table in SKIP_TABLES:
            continue
        suffix = "(%s)" % length if str(length) not in ("0", "") else ""
        columns.setdefault("%s.%s" % (schema, table), []).append({
            "name": col, "type": dtype + suffix, "null": nullable == "YES"})

    primary: dict[str, list[str]] = collections.defaultdict(list)
    for schema, table, col in pks:
        primary["%s.%s" % (schema, table)].append(col)

    foreign: dict[str, list[dict]] = collections.defaultdict(list)
    for s1, t1, c1, s2, t2, c2 in fks:
        foreign["%s.%s" % (s1, t1)].append(
            {"col": c1, "ref": "%s.%s.%s" % (s2, t2, c2)})

    schemas: dict[str, list[str]] = collections.OrderedDict()
    for schema, table in tables:
        if table in SKIP_TABLES:
            continue
        schemas.setdefault(schema, []).append(table)

    for table_list in schemas.values():
        table_list.sort()

    return {
        "source": "%s (postgres:16-alpine, db=%s)" % (CONTAINER, PGDB),
        "generated_by": "scripts/gen_db_erd.py",
        "schemas": schemas,
        "columns": columns,
        "primary_keys": dict(primary),
        "foreign_keys": dict(foreign),
    }


# ---------------------------------------------------------------------------
# Vẽ ERD
# ---------------------------------------------------------------------------

PALETTE = ["#2F5597", "#548235", "#BF8F00", "#C55A11", "#7030A0", "#1F6F6B",
           "#A03030", "#2E75B6", "#7F6000", "#375623", "#833C0B", "#3B3838"]


def _by_module(schema_data: dict) -> dict[str, list[str]]:
    out: dict[str, list[str]] = collections.defaultdict(list)
    for schema, tables in schema_data["schemas"].items():
        for table in tables:
            out[module_of(schema, table)].append(table)
    return out


def _inter_module_edges(schema_data: dict) -> collections.Counter:
    edges = collections.Counter()
    for key, refs in schema_data["foreign_keys"].items():
        schema, table = key.split(".", 1)
        src = module_of(schema, table)
        for ref in refs:
            r_schema = ref["ref"].split(".", 1)[0]
            r_table = ref["ref"].split(".")[1].split(".")[0]
            dst = module_of(r_schema, r_table)
            if src != dst:
                edges[(src, dst)] += 1
    return edges


def draw_overview(schema_data: dict, out_png: Path) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.patches import FancyArrowPatch, FancyBboxPatch

    by_mod = _by_module(schema_data)
    mods = [m for m in MODULES if m in by_mod]
    n_cols, n_rows = 3, 4
    bw, bh, gx, gy = 27.0, 12.5, 5.0, 3.5

    fig, ax = plt.subplots(figsize=(16.5, 10.5), dpi=200)
    ax.set_xlim(0, 100)
    ax.set_ylim(0, 66)
    ax.axis("off")

    pos = {}
    for i, mod in enumerate(mods):
        row, col = divmod(i, n_cols)
        x = 2 + col * (bw + gx)
        y = 64 - (row + 1) * (bh + gy) + gy
        pos[mod] = (x, y)
        color = PALETTE[i % len(PALETTE)]
        ax.add_patch(FancyBboxPatch(
            (x, y), bw, bh, boxstyle="round,pad=0.25,rounding_size=0.8",
            linewidth=1.4, edgecolor=color, facecolor=color, alpha=0.10))
        ax.text(x + 1.0, y + bh - 1.8, mod, fontsize=10.5, fontweight="bold", color=color)
        ax.text(x + 1.0, y + bh - 3.7, "%d bảng" % len(by_mod[mod]),
                fontsize=8, color="#444444")
        names = by_mod[mod]
        for k, table in enumerate(names[:12]):
            ax.text(x + 1.0 + (k % 2) * (bw / 2 - 0.6),
                    y + bh - 5.6 - (k // 2) * 1.85,
                    "• " + table, fontsize=6.4, color="#222222")
        if len(names) > 12:
            ax.text(x + 1.0, y + 1.0, "… +%d bảng" % (len(names) - 12),
                    fontsize=6.2, color="#666666")

    for (src, dst), count in _inter_module_edges(schema_data).items():
        if src not in pos or dst not in pos:
            continue
        x1, y1 = pos[src]
        x2, y2 = pos[dst]
        ax.add_patch(FancyArrowPatch(
            (x1 + bw / 2, y1 + bh / 2), (x2 + bw / 2, y2 + bh / 2),
            connectionstyle="arc3,rad=0.18", arrowstyle="-|>",
            mutation_scale=11, linewidth=0.9, color="#888888", alpha=0.75))
        ax.text((x1 + x2) / 2 + bw / 2, (y1 + y2) / 2 + bh / 2, str(count),
                fontsize=6.5, color="#666666")

    total_tables = sum(len(v) for v in schema_data["schemas"].values())
    total_cols = sum(len(v) for v in schema_data["columns"].values())
    total_fk = sum(len(v) for v in schema_data["foreign_keys"].values())

    ax.text(50, 65.0,
            "Sơ đồ dữ liệu tổng thể theo các module nghiệp vụ — trích xuất trực tiếp "
            "từ PostgreSQL 16",
            ha="center", fontsize=12.5, fontweight="bold")
    ax.text(50, 0.6,
            "Nguồn: docker exec %s psql — information_schema + pg_constraint; %d bảng, "
            "%d cột, %d khoá ngoại." % (CONTAINER, total_tables, total_cols, total_fk),
            ha="center", fontsize=7.5, color="#555555")
    fig.savefig(out_png, bbox_inches="tight", facecolor="white")
    plt.close(fig)


def draw_module(schema_data: dict, mod: str, index: int, out_png: Path) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.patches import FancyBboxPatch

    by_mod = _by_module(schema_data)
    tables = by_mod.get(mod, [])
    if not tables:
        return

    n_cols = 1 if len(tables) <= 3 else (2 if len(tables) <= 8 else 3)
    n_rows = (len(tables) + n_cols - 1) // n_cols
    row_h = 4.2
    fig_h = max(4.0, n_rows * row_h * 0.55 + 1.6)
    fig_w = 15.0 if n_cols > 1 else 9.0

    fig, ax = plt.subplots(figsize=(fig_w, fig_h), dpi=170)
    ax.set_xlim(0, 100)
    ax.set_ylim(0, 100)
    ax.axis("off")

    color = PALETTE[index % len(PALETTE)]
    col_w = 100.0 / n_cols
    step = row_h * 100 / (fig_h * 2.0)

    for k, table in enumerate(tables):
        col, row = k % n_cols, k // n_cols
        x = col * col_w + 1.0
        top = 100 - 3 - row * step
        key = "%s.%s" % ("identity" if mod == "Identity" else
                         "auth" if mod == "Auth" else "public", table)
        cols = schema_data["columns"].get(key, [])
        pk = set(schema_data["primary_keys"].get(key, []))
        fk_cols = {f["col"] for f in schema_data["foreign_keys"].get(key, [])}

        height = 2.0 + 0.52 * len(cols)
        ax.add_patch(FancyBboxPatch(
            (x, top - height), col_w - 2.0, height,
            boxstyle="round,pad=0.15,rounding_size=0.4",
            linewidth=0.9, edgecolor=color, facecolor="white"))
        ax.add_patch(FancyBboxPatch(
            (x, top - 1.7), col_w - 2.0, 1.7,
            boxstyle="round,pad=0.15,rounding_size=0.4",
            linewidth=0.9, edgecolor=color, facecolor=color, alpha=0.85))
        ax.text(x + 0.6, top - 1.15, table, fontsize=6.6,
                fontweight="bold", color="white")
        for j, col_def in enumerate(cols):
            mark = "PK " if col_def["name"] in pk else ("FK " if col_def["name"] in fk_cols else "   ")
            ax.text(x + 0.6, top - 2.3 - j * 0.52,
                    "%s%-22s %s" % (mark, col_def["name"][:22], col_def["type"][:16]),
                    fontsize=4.6, color="#222222", family="DejaVu Sans Mono")

    ax.set_title("ERD module %s — trích xuất từ PostgreSQL (%s)"
                 % (mod, schema_data["source"]), fontsize=10, fontweight="bold")
    fig.savefig(out_png, bbox_inches="tight", facecolor="white")
    plt.close(fig)


def slug(text: str) -> str:
    return re.sub(r"[^a-z0-9]+", "-", text.lower()).strip("-")


def main() -> int:
    parser = argparse.ArgumentParser(description="Sinh schema JSON và ảnh ERD cho báo cáo ĐATN")
    parser.add_argument("--offline", action="store_true",
                        help="Không đọc Docker, dùng lại docs/datn/data/db-schema.json")
    args = parser.parse_args()

    DATA.mkdir(parents=True, exist_ok=True)
    FIG.mkdir(parents=True, exist_ok=True)

    json_path = DATA / "db-schema.json"
    if args.offline:
        if not json_path.exists():
            raise SystemExit("Chưa có %s để chạy --offline." % json_path)
        schema_data = json.loads(json_path.read_text(encoding="utf-8"))
    else:
        schema_data = dump_schema()
        json_path.write_text(json.dumps(schema_data, ensure_ascii=False, indent=1),
                             encoding="utf-8")
        print("đã ghi", json_path)

    total_tables = sum(len(v) for v in schema_data["schemas"].values())
    total_cols = sum(len(v) for v in schema_data["columns"].values())
    total_fk = sum(len(v) for v in schema_data["foreign_keys"].values())
    print("schema: %s" % {k: len(v) for k, v in schema_data["schemas"].items()})
    print("tổng: %d bảng, %d cột, %d khoá ngoại" % (total_tables, total_cols, total_fk))

    draw_overview(schema_data, FIG / "fig-3-4-erd-overview.png")
    print("đã vẽ fig-3-4-erd-overview.png")

    by_mod = _by_module(schema_data)
    for i, mod in enumerate(mods_present(by_mod)):
        out = FIG / ("fig-3-4-erd-%s.png" % slug(mod))
        draw_module(schema_data, mod, i, out)
        print("đã vẽ", out.name)

    return 0


def mods_present(by_mod: dict) -> list[str]:
    return [m for m in MODULES if m in by_mod]


if __name__ == "__main__":
    sys.exit(main())