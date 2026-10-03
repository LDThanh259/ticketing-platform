"""Kiem tra moi $ref trong docs/api/openapi.yaml co tro ve component that khong.

Dung sau moi lan sua OpenAPI: mot $ref treo khong lam generate:api (openapi-typescript)
chay that bai, va nguoi doc cung khong biet minh dang tro sai.
"""
import re
import sys

import yaml

PATH = "docs/api/openapi.yaml"

with open(PATH, encoding="utf-8") as handle:
    doc = yaml.safe_load(handle)

refs = set()


def walk(node):
    if isinstance(node, dict):
        for key, value in node.items():
            if key == "$ref" and isinstance(value, str):
                refs.add(value)
            else:
                walk(value)
    elif isinstance(node, list):
        for value in node:
            walk(value)


walk(doc)

dangling = []
for ref in sorted(refs):
    if not ref.startswith("#/"):
        dangling.append(f"{ref} (khong phai local ref)")
        continue
    current = doc
    for part in ref[2:].split("/"):
        if isinstance(current, dict) and part in current:
            current = current[part]
        else:
            dangling.append(ref)
            break

if dangling:
    print("DANGLING $ref:")
    for ref in dangling:
        print("  ", ref)
    sys.exit(1)

print(f"OK: {len(refs)} $ref, khong co ref treo.")
for ref in sorted(refs):
    if any(token in ref for token in ("Admission", "OrganizationId", "GateId", "ShowIdPath")):
        print("  ", ref)