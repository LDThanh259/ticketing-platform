#!/usr/bin/env python3
"""Đọc cấu hình quét lỗ hổng từ .github/ci-security.yml và xuất outputs cho CI.

File cấu hình là YAML tối giản một cấp (key: true/false) — parser ở đây chỉ
chấp nhận đúng dạng đó để không cần kéo thêm dependency ngoài stdlib. Thiếu
file hoặc thiếu khóa: mặc định `false` (CI không chạy scan, không chặn release).
Giá trị không phải true/false: dừng kèm lỗi rõ ràng.

Outputs (viết vào GITHUB_OUTPUT) dùng cho `if:` của từng step/job trong
.github/workflows/ci.yml:
  nuget_audit, npm_audit, sbom_syft, trivy_filesystem, trivy_images
"""
from __future__ import annotations

import os
import re
import sys
from pathlib import Path


CONFIG_RELATIVE = Path(".github") / "ci-security.yml"
SECURITY_FLAGS = (
    "nuget_audit",
    "npm_audit",
    "sbom_syft",
    "trivy_filesystem",
    "trivy_images",
)
_LINE = re.compile(r"^\s*([A-Za-z0-9_-]+)\s*:\s*(\S+)\s*(?:#.*)?$")


def parse_config(text: str) -> dict[str, bool]:
    """Phân tích YAML tối giản; comment (#) và dòng trống bị bỏ qua."""
    values: dict[str, bool] = {}
    for lineno, raw in enumerate(text.splitlines(), start=1):
        stripped = raw.strip()
        if not stripped or stripped.startswith("#"):
            continue
        match = _LINE.match(raw)
        if not match:
            raise ValueError(f"ci-security.yml:{lineno}: không phân tích được dòng: {raw!r}")
        key, value = match.group(1), match.group(2)
        lowered = value.lower()
        if lowered not in ("true", "false"):
            raise ValueError(
                f"ci-security.yml:{lineno}: khóa '{key}' phải là true/false, nhận được '{value}'"
            )
        values[key] = lowered == "true"
    return values


def load_flags(root: Path) -> dict[str, bool]:
    """Đọc file cấu hình; thiếu file/khóa => false cho khóa đó."""
    path = root / CONFIG_RELATIVE
    if not path.is_file():
        return {name: False for name in SECURITY_FLAGS}
    parsed = parse_config(path.read_text(encoding="utf-8"))
    return {name: parsed.get(name, False) for name in SECURITY_FLAGS}


def main(argv=None) -> int:
    argv = list(sys.argv[1:] if argv is None else argv)
    root = Path(argv[0]) if argv else Path.cwd()
    try:
        flags = load_flags(root)
    except (OSError, UnicodeError, ValueError) as error:
        print(f"::error::{error}", file=sys.stderr)
        return 1
    output_path = os.environ.get("GITHUB_OUTPUT")
    lines = [f"{name}={str(flags[name]).lower()}" for name in SECURITY_FLAGS]
    if output_path:
        with Path(output_path).open("a", encoding="utf-8") as output:
            output.write("\n".join(lines) + "\n")
    else:
        print("\n".join(lines))
    summary_path = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary_path:
        with Path(summary_path).open("a", encoding="utf-8") as summary:
            summary.write("\n### CI security scans\n\n| Scan | Enabled |\n| --- | --- |\n")
            for name in SECURITY_FLAGS:
                summary.write(f"| {name} | {str(flags[name]).lower()} |\n")
            summary.write("\nNguồn: .github/ci-security.yml\n")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
