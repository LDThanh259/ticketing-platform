# -*- coding: utf-8 -*-
"""
Sinh 3 so do con thieu cho bao cao DATN:
  - fig-3-1-architecture.png : so do kien truc tong the
  - fig-3-2-erd.png          : mo hinh du lieu tong quat
  - fig-3-6-deployment.png   : so do trien khai

Chi doc tuan ra so do tu docs/diagrams/ (khong sua source).
Yeu cau: matplotlib (da co trong moi truong).
"""

from pathlib import Path

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.patches import FancyBboxPatch, FancyArrowPatch

REPO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = REPO_ROOT / "docs" / "datn" / "figures"
OUT_DIR.mkdir(parents=True, exist_ok=True)

# Vietnamese diacritics: Times New Roman on Windows, fallback DejaVu Sans.
for family in ("Times New Roman", "DejaVu Sans"):
    try:
        matplotlib.rcParams["font.family"] = family
        break
    except Exception:
        continue

BLUE = "#DCE9F7"
GREEN = "#DDF0E3"
ORANGE = "#FBE6D2"
GREY = "#ECECEC"
YELLOW = "#FFF4CC"
PURPLE = "#E8E0F5"

EDGE = "#44546A"


def box(ax, x, y, w, h, text, fill=BLUE, size=9, bold=False, edge=EDGE):
    p = FancyBboxPatch(
        (x - w / 2, y - h / 2), w, h,
        boxstyle="round,pad=0.02,rounding_size=0.08",
        linewidth=1.0, edgecolor=edge, facecolor=fill,
    )
    ax.add_patch(p)
    ax.text(x, y, text, ha="center", va="center", fontsize=size,
            fontweight="bold" if bold else "normal", wrap=True)


def group(ax, x, y, w, h, title, fill="#F7F9FC"):
    p = FancyBboxPatch(
        (x - w / 2, y - h / 2), w, h,
        boxstyle="round,pad=0.02,rounding_size=0.12",
        linewidth=1.2, edgecolor="#8EA9C1", facecolor=fill, linestyle="--",
    )
    ax.add_patch(p)
    ax.text(x - w / 2 + 0.12, y + h / 2 - 0.16, title, ha="left", va="top",
            fontsize=10, fontweight="bold", color="#1F3864")


def arrow(ax, x1, y1, x2, y2, style="-|>", color=EDGE, ls="-", lw=1.2, rad=0.0):
    a = FancyArrowPatch(
        (x1, y1), (x2, y2), arrowstyle=style, mutation_scale=12,
        linewidth=lw, color=color, linestyle=ls,
        connectionstyle=f"arc3,rad={rad}",
        shrinkA=2, shrinkB=2,
    )
    ax.add_patch(a)


def canvas(w, h, title):
    fig, ax = plt.subplots(figsize=(w, h))
    ax.set_xlim(0, 16)
    ax.set_ylim(0, 10)
    ax.axis("off")
    ax.set_title(title, fontsize=14, fontweight="bold", pad=14)
    return fig, ax


# ---------------------------------------------------------------------------
# Hinh 3.1 — Kien truc tong the
# ---------------------------------------------------------------------------

def fig_architecture():
    fig, ax = canvas(15, 9.5, "Hình 3.1. Sơ đồ kiến trúc tổng thể")

    # Clients
    group(ax, 8, 9.0, 15.2, 1.2, "Client")
    box(ax, 3.2, 8.95, 3.4, 0.75, "React SPA\n(browser)", GREEN, 9)
    box(ax, 7.2, 8.95, 3.2, 0.75, "Nginx\n(serve SPA + proxy)", GREY, 9)
    box(ax, 11.6, 8.95, 3.6, 0.75, "Android WebView\n(scanner tại cổng)", GREEN, 9)

    # API
    group(ax, 8, 7.25, 15.2, 1.25, "Backend — ASP.NET Core (net10.0)")
    box(ax, 4.2, 7.2, 3.6, 0.8, "Ticketing.Api\nAPI + BFF session", BLUE, 9, True)
    box(ax, 8.0, 7.2, 3.4, 0.8, "SignalR\nAvailabilityHub", YELLOW, 9)
    box(ax, 11.9, 7.2, 4.0, 0.8, "TicketIssuance.Worker\n(host riêng)", ORANGE, 9)

    # Modules
    group(ax, 8, 4.95, 15.2, 2.9, "10 module nghiệp vụ (modular monolith)")
    mods = [
        "Identity\nRBAC · MFA · OIDC", "Catalog\nEvent · Show · TicketType",
        "MapDefinition\nSơ đồ · Phiên bản", "Inventory\nUnit · Bucket · Hold",
        "Booking\nHold · Order",
        "Payment\nAttempt · Refund", "Ticketing\nTicket · QR ES256",
        "Admission\nGate · Check-in", "Media\nUpload · Variant",
        "Notification\nTemplate · Email/Push",
    ]
    xs = [2.5, 5.3, 8.0, 10.7, 13.5]
    for i, m in enumerate(mods):
        row = 0 if i < 5 else 1
        box(ax, xs[i % 5], 5.55 - row * 1.15, 2.5, 0.85, m, PURPLE, 8)

    # Data
    group(ax, 4.1, 2.55, 7.4, 1.3, "Dữ liệu")
    box(ax, 2.2, 2.5, 1.9, 0.75, "PostgreSQL 16\n(source of truth)", BLUE, 8)
    box(ax, 4.3, 2.5, 1.6, 0.75, "Redis 7.4\ncache", GREY, 8)
    box(ax, 6.2, 2.5, 1.9, 0.75, "RabbitMQ 4.3\nmột số tích hợp", ORANGE, 8)

    # Storage + external
    group(ax, 12.0, 2.55, 7.4, 1.3, "Lưu trữ & dịch vụ ngoài")
    box(ax, 10.3, 2.5, 1.9, 0.75, "MinIO\nmedia", GREY, 8)
    box(ax, 12.4, 2.5, 1.9, 0.75, "PayPal\n thanh toán", GREEN, 8)
    box(ax, 14.5, 2.5, 1.9, 0.75, "Brevo · FCM\nemail · push", GREEN, 8)

    # Observability
    group(ax, 8, 0.95, 15.2, 1.0, "Giám sát")
    box(ax, 3.6, 0.9, 3.0, 0.6, "OpenTelemetry Collector", GREY, 8)
    box(ax, 7.4, 0.9, 3.0, 0.6, "Prometheus v3.14", YELLOW, 8)
    box(ax, 11.2, 0.9, 3.0, 0.6, "Alertmanager v0.34", YELLOW, 8)
    box(ax, 14.2, 0.9, 2.6, 0.6, "Serilog", GREY, 8)

    # arrows
    arrow(ax, 3.2, 8.55, 4.2, 7.6)
    arrow(ax, 7.2, 8.55, 7.2, 7.6, style="<|-|>")
    arrow(ax, 11.6, 8.55, 11.9, 7.6)
    arrow(ax, 8.0, 6.8, 8.0, 6.0)
    arrow(ax, 4.0, 6.95, 4.0, 6.0)
    arrow(ax, 12.0, 6.95, 12.0, 6.0)
    for x in (2.5, 5.3, 8.0, 10.7, 13.5):
        arrow(ax, x, 5.1, x, 3.4)
    arrow(ax, 10.3, 2.1, 12.4, 2.1, style="<|-|>")
    for x in (3.6, 7.4, 11.2):
        arrow(ax, x, 1.5, x, 1.2, style="-")
    ax.text(8.0, 1.35, "log · metric · trace", ha="center", fontsize=8, color="#555555")

    fig.tight_layout()
    fig.savefig(OUT_DIR / "fig-3-1-architecture.png", dpi=200, bbox_inches="tight")
    plt.close(fig)


# ---------------------------------------------------------------------------
# Hinh 3.2 — ERD tong quat (11 chu de du lieu)
# ---------------------------------------------------------------------------

def fig_erd():
    fig, ax = canvas(15, 9.5, "Hình 3.2. Mô hình dữ liệu tổng quát theo 11 DbContext")
    ax.set_xlim(0, 16)
    ax.set_ylim(0, 10)

    # centre: Booking
    group(ax, 8, 5.2, 4.6, 2.2, "Booking (DbContext)")
    box(ax, 8, 5.85, 4.1, 0.6, "orders  ·  order_items", BLUE, 8, True)
    box(ax, 8, 5.2, 4.1, 0.6, "holds  ·  hold_items", BLUE, 8)
    box(ax, 8, 4.55, 4.1, 0.6, "booking_idempotency_records", BLUE, 8)

    # left column
    group(ax, 3.0, 7.6, 4.4, 2.6, "Catalog")
    for i, t in enumerate(["events", "shows", "ticket_types", "venues", "event_categories"]):
        box(ax, 3.0, 8.5 - i * 0.45, 3.9, 0.36, t, GREEN, 7.5)

    group(ax, 3.0, 4.0, 4.4, 1.9, "MapDefinition")
    for i, t in enumerate(["sections / rows / seat_definitions", "map_versions", "venue_map_images"]):
        box(ax, 3.0, 4.65 - i * 0.5, 3.9, 0.4, t, GREEN, 7.5)

    group(ax, 3.0, 1.7, 4.4, 1.6, "Inventory")
    for i, t in enumerate(["inventory_units", "inventory_buckets", "inventory_bucket_holds"]):
        box(ax, 3.0, 2.2 - i * 0.45, 3.9, 0.36, t, GREEN, 7.5)

    # right column
    group(ax, 13.0, 7.9, 4.6, 2.0, "Ticketing")
    for i, t in enumerate(["tickets", "ticket_qr_issue_audits", "ticket_issuance_failures"]):
        box(ax, 13.0, 8.5 - i * 0.45, 4.1, 0.36, t, ORANGE, 7.5)

    group(ax, 13.0, 5.4, 4.6, 2.0, "Payment")
    for i, t in enumerate(["payment_attempts", "provider_fee_records", "payment_exceptions"]):
        box(ax, 13.0, 6.0 - i * 0.45, 4.1, 0.36, t, ORANGE, 7.5)

    group(ax, 13.0, 2.9, 4.6, 2.0, "Admission")
    for i, t in enumerate(["check_ins · scan_attempts", "gates · check_in_assignments", "offline_checkin_*"]):
        box(ax, 13.0, 3.5 - i * 0.45, 4.1, 0.36, t, ORANGE, 7.5)

    # top right: Identity
    group(ax, 8, 8.9, 5.2, 1.4, "Identity + Auth")
    box(ax, 6.3, 8.9, 2.3, 0.55, "users · roles\npermissions", GREY, 7.5)
    box(ax, 9.7, 8.9, 2.3, 0.55, "sessions · audit_logs\nOpenIddict (auth)", GREY, 7.5)

    # bottom: Media + Notification
    group(ax, 8, 1.6, 5.2, 1.5, "Media · Notification")
    box(ax, 6.4, 1.9, 2.2, 0.55, "media_assets\nmedia_variants", GREY, 7.5)
    box(ax, 8.0, 1.1, 2.2, 0.55, "media_upload_*", GREY, 7.5)
    box(ax, 9.6, 1.9, 2.2, 0.55, "notifications\ntemplates · versions", GREY, 7.5)

    # relations with cardinality
    arrow(ax, 5.4, 6.6, 6.2, 5.9, style="-|>", color="#1F3864")
    ax.text(5.75, 6.45, "1 : N", fontsize=7, color="#1F3864")
    arrow(ax, 5.2, 5.3, 5.9, 5.2, style="-|>", color="#1F3864")
    ax.text(5.5, 5.45, "1 : N", fontsize=7, color="#1F3864")
    arrow(ax, 5.2, 2.6, 5.9, 4.6, style="-|>", color="#1F3864")
    ax.text(5.3, 3.4, "cung cấp\nunit/bucket", fontsize=7, color="#1F3864")

    arrow(ax, 10.8, 5.9, 11.9, 6.6, style="-|>", color="#C55A11")
    ax.text(11.2, 6.5, "1 : N", fontsize=7, color="#C55A11")
    arrow(ax, 10.9, 5.2, 11.9, 5.2, style="-|>", color="#C55A11")
    ax.text(11.3, 5.4, "1 : N", fontsize=7, color="#C55A11")
    arrow(ax, 10.8, 4.6, 11.9, 3.6, style="-|>", color="#C55A11")
    ax.text(11.0, 3.9, "1 : N", fontsize=7, color="#C55A11")

    arrow(ax, 8.0, 6.3, 8.0, 8.2, style="-|>", color="#7F7F7F")
    ax.text(8.15, 7.3, "actor", fontsize=7, color="#7F7F7F")

    arrow(ax, 8.0, 4.4, 8.0, 2.5, style="<|-|>", color="#7F7F7F", ls="--")
    ax.text(8.15, 3.4, "tham chiếu\nGuid mềm", fontsize=7, color="#7F7F7F")

    ax.text(0.3, 0.3,
            "Ghi chú: các mũi tên chỉ thể hiện quan hệ nghiệp vụ chính, không phải toàn bộ foreign key. "
            "Cross-module chủ yếu dùng khóa Guid mềm; một số liên kết dùng shadow entity (OrderItemLink, TicketPrincipal).",
            fontsize=7, color="#555555")

    fig.tight_layout()
    fig.savefig(OUT_DIR / "fig-3-2-erd.png", dpi=200, bbox_inches="tight")
    plt.close(fig)


# ---------------------------------------------------------------------------
# Hinh 3.6 — Trien khai
# ---------------------------------------------------------------------------

def fig_deployment():
    fig, ax = canvas(15, 9.5, "Hình 3.7. Sơ đồ triển khai với Docker Compose")
    ax.set_xlim(0, 16)
    ax.set_ylim(0, 10)

    group(ax, 8, 5.2, 15.0, 9.2, "Host triển khai — Docker Engine", "#F2F6FC")

    # services
    group(ax, 4.2, 7.9, 6.6, 1.6, "Web tier")
    box(ax, 2.4, 7.9, 2.4, 0.8, "frontend\nnginx:1.27\n3000 → 80", GREEN, 8)
    box(ax, 5.4, 7.9, 2.4, 0.8, "backend\nticketing-api\n5000 → 8080", BLUE, 8)

    group(ax, 11.9, 7.9, 6.4, 1.6, "Worker")
    box(ax, 11.9, 7.9, 4.6, 0.8, "ticket-issuance-worker\nphát hành vé từ outbox", ORANGE, 8)

    group(ax, 4.2, 5.6, 6.6, 2.4, "Data services")
    box(ax, 2.4, 6.1, 2.4, 0.7, "postgres:16\n5433 → 5432\nvolume pgdata", BLUE, 8)
    box(ax, 5.4, 6.1, 2.4, 0.7, "rabbitmq:4.3\n5672 · 15672\nvolume", ORANGE, 8)
    box(ax, 2.4, 5.1, 2.4, 0.7, "redis:7.4\ncache", GREY, 8)
    box(ax, 5.4, 5.1, 2.4, 0.7, "minio\n9000 · 9001\nvolume", GREY, 8)

    group(ax, 11.9, 5.6, 6.4, 2.4, "Observability")
    box(ax, 10.2, 6.1, 2.2, 0.7, "otel-collector\n0.143", YELLOW, 8)
    box(ax, 12.6, 6.1, 2.2, 0.7, "prometheus\n3.14 · 9090", YELLOW, 8)
    box(ax, 10.2, 5.1, 2.2, 0.7, "alertmanager\n0.34 · 9093", YELLOW, 8)
    box(ax, 12.6, 5.1, 2.2, 0.7, "redisinsight\n5540", GREY, 8)

    # init jobs
    group(ax, 4.2, 3.5, 6.6, 1.2, "Khởi tạo một lần")
    box(ax, 2.6, 3.5, 2.4, 0.6, "data-protection-keys", GREY, 7.5)
    box(ax, 5.6, 3.5, 2.6, 0.6, "auth-certificate-store\nqr-key-init", GREY, 7.5)

    group(ax, 11.9, 3.5, 6.4, 1.2, "Reverse proxy nội bộ")
    box(ax, 11.9, 3.5, 4.6, 0.6, "admission-proxy\n(đi tới backend cổng)", GREY, 7.5)

    # internet / user
    group(ax, 8, 1.4, 15.0, 1.3, "Người dùng")
    box(ax, 3.6, 1.4, 3.0, 0.6, "Trình duyệt\n(HTTPS)", GREEN, 8)
    box(ax, 7.4, 1.4, 3.0, 0.6, "Máy quét Android\n(WebView)", GREEN, 8)
    box(ax, 11.4, 1.4, 3.2, 0.6, "Provider ngoài\nPayPal · Brevo · FCM", ORANGE, 8)

    # arrows
    arrow(ax, 3.6, 1.75, 3.6, 7.45, style="<|-|>")
    ax.text(3.75, 4.2, "3000", fontsize=7, color="#555555")
    arrow(ax, 7.4, 1.75, 7.4, 7.45, style="<|-|>")
    ax.text(7.55, 4.2, "5000", fontsize=7, color="#555555")
    arrow(ax, 11.4, 1.75, 11.4, 4.0, style="<|-|>")
    ax.text(11.55, 2.9, "webhook", fontsize=7, color="#555555")
    arrow(ax, 3.6, 7.5, 4.4, 7.5, style="<|-|>")
    arrow(ax, 5.4, 7.45, 9.6, 7.45, style="<|-|>")
    arrow(ax, 5.4, 6.1, 7.2, 6.1, style="<|-|>")
    arrow(ax, 11.9, 7.45, 14.2, 6.5, style="-|>")
    ax.text(13.3, 7.0, "outbox", fontsize=7, color="#555555")

    fig.tight_layout()
    fig.savefig(OUT_DIR / "fig-3-7-deployment.png", dpi=200, bbox_inches="tight")
    plt.close(fig)


if __name__ == "__main__":
    fig_architecture()
    fig_erd()
    fig_deployment()
    for f in sorted(OUT_DIR.glob("*.png")):
        print("saved:", f)