#!/usr/bin/env python3
"""Verify payment sandbox opt-in reaches the backend without relaxing other guards."""

import json
import os
from pathlib import Path
import subprocess


ROOT = Path(__file__).resolve().parents[3]


def render(allow_sandbox):
    environment = os.environ.copy()
    environment.update(
        PUBLIC_URL="https://tickets.example.com",
        POSTGRES_HOST="database.example.com",
        POSTGRES_PASSWORD="ci-config-validation-only",
        REDIS_PASSWORD="ci-config-validation-only",
        PAYMENT_VNPAY_ENABLED="true",
        PAYPAL_BASE_URL="https://api-m.sandbox.paypal.com",
        VNPAY_BASE_URL="https://sandbox.vnpayment.vn/paymentv2/vpcpay.html",
    )
    environment.pop("PAYMENT_ALLOW_SANDBOX_IN_PRODUCTION", None)
    if allow_sandbox is not None:
        environment["PAYMENT_ALLOW_SANDBOX_IN_PRODUCTION"] = allow_sandbox
    result = subprocess.run(
        ["docker", "compose", "--env-file", "production/.env.vps.example",
         "-p", "ticketing-payment-config-test",
         "-f", "production/docker-compose.yml",
         "-f", "production/docker-compose.vps.yml",
         "-f", "production/docker-compose.vps.external-db.yml",
         "config", "--format", "json"],
        cwd=ROOT, env=environment, capture_output=True, text=True, check=True,
    )
    return json.loads(result.stdout)["services"]["backend"]["environment"]


if __name__ == "__main__":
    for value in (None, "false", "true"):
        backend = render(value)
        assert str(backend["Payment__AllowSandboxInProduction"]).lower() == (value or "false")
        assert backend["PayPal__BaseUrl"] == "https://api-m.sandbox.paypal.com"
        assert backend["VNPay__BaseUrl"] == "https://sandbox.vnpayment.vn/paymentv2/vpcpay.html"
        assert str(backend["Payment__Vnpay__Enabled"]).lower() == "true"
        assert backend["ASPNETCORE_ENVIRONMENT"] == "Production"
        assert backend["Deployment__Tier"] == "production"
        assert str(backend["Payment__SimulateWebhook__Enabled"]).lower() == "false"
        assert str(backend["Identity__Mfa__Enabled"]).lower() == "true"
        assert str(backend["Jwt__RequireHttpsMetadata"]).lower() == "true"
        assert backend["PayPal__ReturnUrl"] == "https://tickets.example.com/payment/paypal/return"
    print("PASS: payment sandbox defaults off, opt-in propagates, Production guards remain enabled")
