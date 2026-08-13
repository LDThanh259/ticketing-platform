-- =============================================================================
-- Sprint 0 Spike Schema — V001: Core booking tables
-- Target: PostgreSQL 16
-- Connection: ticketing_spike / spike_user
-- WARNING: Spike-only schema. Do NOT use in production.
-- =============================================================================

-- Extensions
CREATE EXTENSION IF NOT EXISTS "pgcrypto";

-- ---------------------------------------------------------------------------
-- inventory_units — Reserved seating (one row per physical seat)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inventory_units (
    id              UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    show_id         UUID        NOT NULL,
    label           TEXT        NOT NULL,           -- "A1", "B12", etc.
    section         TEXT,                           -- Optional grouping
    status          TEXT        NOT NULL DEFAULT 'AVAILABLE'
                                CHECK (status IN ('AVAILABLE', 'HELD', 'SOLD')),
    active_hold_id  UUID,
    hold_expires_at TIMESTAMPTZ,
    sold_at         TIMESTAMPTZ,
    version         BIGINT      NOT NULL DEFAULT 0,
    created_at      TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- One active hold per seat (partial index on active HELD rows)
CREATE UNIQUE INDEX IF NOT EXISTS idx_inventory_units_active_hold
    ON inventory_units (id, active_hold_id)
    WHERE status = 'HELD' AND active_hold_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_inventory_units_show_status
    ON inventory_units (show_id, status);

CREATE INDEX IF NOT EXISTS idx_inventory_units_hold_expires
    ON inventory_units (hold_expires_at)
    WHERE status = 'HELD';

-- ---------------------------------------------------------------------------
-- inventory_buckets — General admission (counter per ticket type per show)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inventory_buckets (
    id                UUID    PRIMARY KEY DEFAULT gen_random_uuid(),
    show_id           UUID    NOT NULL,
    ticket_type_id    UUID    NOT NULL,
    ticket_type_name  TEXT    NOT NULL,
    sellable_capacity INT     NOT NULL CHECK (sellable_capacity >= 0),
    sold_quantity     INT     NOT NULL DEFAULT 0 CHECK (sold_quantity >= 0),
    held_quantity     INT     NOT NULL DEFAULT 0 CHECK (held_quantity >= 0),
    created_at        TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (show_id, ticket_type_id),
    CONSTRAINT no_overbooking CHECK (held_quantity + sold_quantity <= sellable_capacity)
);

CREATE INDEX IF NOT EXISTS idx_inventory_buckets_show
    ON inventory_buckets (show_id);

-- ---------------------------------------------------------------------------
-- holds — Active seat/GA holds for buyers
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS holds (
    id               UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    show_id          UUID        NOT NULL,
    actor_id         TEXT        NOT NULL,          -- user_id or session_id
    hold_type        TEXT        NOT NULL CHECK (hold_type IN ('RESERVED', 'GA')),
    status           TEXT        NOT NULL DEFAULT 'ACTIVE'
                                 CHECK (status IN ('ACTIVE', 'EXPIRED', 'CONVERTED', 'RELEASED')),
    expires_at       TIMESTAMPTZ NOT NULL,          -- Always from DB now() + interval
    created_at       TIMESTAMPTZ NOT NULL DEFAULT now(),
    idempotency_key  TEXT,
    converted_to_order_id UUID
);

CREATE INDEX IF NOT EXISTS idx_holds_actor_status
    ON holds (actor_id, status);

CREATE INDEX IF NOT EXISTS idx_holds_expires
    ON holds (expires_at)
    WHERE status = 'ACTIVE';

-- ---------------------------------------------------------------------------
-- hold_items — Line items within a hold
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS hold_items (
    id                  UUID    PRIMARY KEY DEFAULT gen_random_uuid(),
    hold_id             UUID    NOT NULL REFERENCES holds(id) ON DELETE CASCADE,
    inventory_unit_id   UUID    REFERENCES inventory_units(id),   -- For RESERVED
    bucket_id           UUID    REFERENCES inventory_buckets(id),  -- For GA
    quantity            INT     NOT NULL DEFAULT 1 CHECK (quantity > 0),
    created_at          TIMESTAMPTZ NOT NULL DEFAULT now(),
    CHECK (
        (inventory_unit_id IS NOT NULL AND bucket_id IS NULL) OR
        (inventory_unit_id IS NULL AND bucket_id IS NOT NULL)
    )
);

CREATE INDEX IF NOT EXISTS idx_hold_items_hold
    ON hold_items (hold_id);

CREATE INDEX IF NOT EXISTS idx_hold_items_unit
    ON hold_items (inventory_unit_id)
    WHERE inventory_unit_id IS NOT NULL;

-- ---------------------------------------------------------------------------
-- idempotency_records — Prevent duplicate operations
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS idempotency_records (
    id                  UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    scope               TEXT        NOT NULL,       -- e.g. 'holds', 'orders'
    actor_id            TEXT        NOT NULL,
    key_hash            TEXT        NOT NULL,       -- SHA-256(idempotency_key)
    request_fingerprint TEXT        NOT NULL,       -- SHA-256(canonical request body)
    status              TEXT        NOT NULL DEFAULT 'PROCESSING'
                                    CHECK (status IN ('PROCESSING', 'COMPLETED', 'FAILED_RETRYABLE')),
    resource_id         UUID,                       -- ID of created resource
    response_status     INT,
    response_body       JSONB,
    created_at          TIMESTAMPTZ NOT NULL DEFAULT now(),
    expires_at          TIMESTAMPTZ NOT NULL,       -- key retention window
    UNIQUE (scope, actor_id, key_hash)
);

CREATE INDEX IF NOT EXISTS idx_idempotency_expires
    ON idempotency_records (expires_at);

-- ---------------------------------------------------------------------------
-- orders — Minimal order table for payment race testing
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS orders (
    id              UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    hold_id         UUID        UNIQUE REFERENCES holds(id),
    actor_id        TEXT        NOT NULL,
    status          TEXT        NOT NULL DEFAULT 'PENDING_PAYMENT'
                                CHECK (status IN (
                                    'PENDING_PAYMENT',
                                    'PAID',
                                    'EXPIRED',
                                    'CANCELLED',
                                    'LATE_SUCCESS_REFUND_PENDING'
                                )),
    amount_minor    BIGINT      NOT NULL,           -- VND, no decimals
    currency        TEXT        NOT NULL DEFAULT 'VND',
    expires_at      TIMESTAMPTZ NOT NULL,
    paid_at         TIMESTAMPTZ,
    created_at      TIMESTAMPTZ NOT NULL DEFAULT now()
);

-- Prevent one hold → multiple orders
CREATE UNIQUE INDEX IF NOT EXISTS idx_orders_hold
    ON orders (hold_id)
    WHERE hold_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS idx_orders_status
    ON orders (status);

-- ---------------------------------------------------------------------------
-- payment_events — Incoming IPN/webhook events (for payment race test)
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS payment_events (
    id                  UUID        PRIMARY KEY DEFAULT gen_random_uuid(),
    provider            TEXT        NOT NULL DEFAULT 'VNPAY',
    provider_event_id   TEXT        NOT NULL,       -- vnp_TxnRef or similar
    order_id            UUID        REFERENCES orders(id),
    event_type          TEXT        NOT NULL,       -- 'PAYMENT_SUCCESS', 'PAYMENT_FAILED'
    amount_minor        BIGINT      NOT NULL,
    currency            TEXT        NOT NULL DEFAULT 'VND',
    raw_payload         JSONB,
    processed_at        TIMESTAMPTZ,
    outcome             TEXT,                       -- 'PAID', 'LATE_SUCCESS_REFUND_PENDING', etc.
    created_at          TIMESTAMPTZ NOT NULL DEFAULT now(),
    UNIQUE (provider, provider_event_id)            -- dedup by provider event ID
);

CREATE INDEX IF NOT EXISTS idx_payment_events_order
    ON payment_events (order_id);
