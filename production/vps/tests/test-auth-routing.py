#!/usr/bin/env python3
"""Validate merged OIDC routing with example values, without starting services."""

import json
import os
from pathlib import Path
import re
import subprocess
from urllib.parse import urlsplit


ROOT = Path(__file__).resolve().parents[3]
PUBLIC_URL = "https://tickets.example.com"


def check_auth_token_log_policy(path):
    text = path.read_text(encoding="utf-8")
    for route in ("/auth/confirm-email", "/auth/reset-password"):
        match = re.search(rf"location\s*=\s*{re.escape(route)}\s*\{{([^}}]*)\}}", text)
        assert match, f"{path}: missing exact SPA location for {route}"
        body = match.group(1)
        assert re.search(r"^\s*access_log\s+off\s*;", body, re.MULTILINE), (
            f"{path}: access logging must be disabled for {route}"
        )
        assert re.search(r"^\s*error_log\s+/dev/null\s*;", body, re.MULTILINE), (
            f"{path}: error logging must be disabled for {route}"
        )
        assert re.search(
            r'^\s*add_header\s+Referrer-Policy\s+"no-referrer"\s+always\s*;',
            body,
            re.MULTILINE,
        ), f"{path}: token URL must not be sent as a Referer"
        assert re.search(r"^\s*try_files\s+/index\.html\s+=404\s*;", body, re.MULTILINE), (
            f"{path}: token route must serve the SPA without an internal redirect"
        )


def render(*files, environment_overrides=None):
    environment = os.environ.copy()
    environment.update(
        PUBLIC_URL=PUBLIC_URL,
        POSTGRES_HOST="database.example.com",
        POSTGRES_PASSWORD="ci-config-validation-only",
        REDIS_PASSWORD="ci-config-validation-only",
        IDENTITY_MFA_REQUIRE_FOR_PRIVILEGED_ACTIONS="true",
    )
    environment.update(environment_overrides or {})
    command = [
        "docker", "compose", "--env-file", "production/.env.vps.example",
        "-p", "ticketing-auth-routing-test",
    ]
    for file in files:
        command.extend(["-f", f"production/{file}"])
    result = subprocess.run(
        command + ["config", "--format", "json"],
        cwd=ROOT, env=environment, capture_output=True, text=True, check=True,
    )
    return json.loads(result.stdout)


def check_production(config, label, require_privileged_mfa=True):
    environment = config["services"]["backend"]["environment"]
    issuer = environment.get("AuthServer__Issuer")
    internal_issuer = environment.get("AuthServer__InternalIssuer")
    assert issuer == PUBLIC_URL + "/", f"{label}: unexpected public issuer"
    assert internal_issuer == issuer, (
        f"{label}: BFF discovery/token requests must use the public HTTPS issuer; "
        "the development HTTP backend URL is rejected by production OpenIddict"
    )
    assert urlsplit(internal_issuer).scheme == "https", f"{label}: HTTPS required"
    assert environment.get("Jwt__Authority") == issuer, f"{label}: JWT issuer mismatch"
    assert str(environment.get("Jwt__RequireHttpsMetadata")).lower() == "true", (
        f"{label}: HTTPS metadata validation must stay enabled"
    )
    assert str(environment.get("Identity__Mfa__Enabled")).lower() == "true", (
        f"{label}: account MFA must remain enabled in Production"
    )
    assert str(environment.get("Identity__Mfa__RequireForPrivilegedActions")).lower() == (
        str(require_privileged_mfa).lower()
    ), f"{label}: privileged-action MFA setting was not propagated"
    print(f"PASS: {label} uses HTTPS for BFF discovery and token operations")


if __name__ == "__main__":
    check_auth_token_log_policy(ROOT / "production/vps/nginx.conf")
    check_auth_token_log_policy(ROOT / "production/frontend/nginx.conf")

    base_files = ["docker-compose.yml"]
    local = render(*base_files)
    assert local["services"]["backend"]["environment"]["AuthServer__InternalIssuer"] == (
        "http://backend:8080/"
    ), "Development internal routing changed"
    print("PASS: development retains its internal HTTP routing")

    vps_files = base_files + ["docker-compose.vps.yml"]
    check_production(render(*vps_files), "VPS local PostgreSQL")
    external_files = vps_files + ["docker-compose.vps.external-db.yml"]
    check_production(render(*external_files), "VPS external PostgreSQL")
    check_production(
        render(*external_files, "docker-compose.vps.maintenance.yml"),
        "VPS maintenance",
    )

    for files, label in [
        (vps_files, "VPS local PostgreSQL"),
        (external_files, "VPS external PostgreSQL"),
        (external_files + ["docker-compose.vps.maintenance.yml"], "VPS maintenance"),
    ]:
        check_production(
            render(*files, environment_overrides={
                "IDENTITY_MFA_ENABLED": "false",
                "IDENTITY_MFA_REQUIRE_FOR_PRIVILEGED_ACTIONS": "false",
            }),
            label + " with optional privileged MFA",
            require_privileged_mfa=False,
        )
    print("PASS: privileged MFA is configurable without disabling account MFA")
