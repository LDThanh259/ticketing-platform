#!/usr/bin/env python3
"""Validate merged OIDC routing with example values, without starting services."""

import json
import os
from pathlib import Path
import subprocess
from urllib.parse import urlsplit


ROOT = Path(__file__).resolve().parents[3]
PUBLIC_URL = "https://tickets.example.com"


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
