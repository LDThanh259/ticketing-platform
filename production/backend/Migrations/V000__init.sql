-- Sprint 01 foundation schema (identity/session/audit/outbox/inbox).
-- Idempotent: safe to re-apply; MigrationRunner also tracks versions in schema_migrations.

CREATE TABLE IF NOT EXISTS schema_migrations (
    version text PRIMARY KEY,
    applied_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS users (
    id uuid PRIMARY KEY,
    external_subject text NOT NULL,
    email_normalized text,
    display_name text,
    status text NOT NULL DEFAULT 'active',
    security_stamp text,
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT users_external_subject_uq UNIQUE (external_subject)
);

CREATE TABLE IF NOT EXISTS organizations (
    id uuid PRIMARY KEY,
    legal_name text NOT NULL,
    display_name text NOT NULL,
    status text NOT NULL DEFAULT 'active',
    version int NOT NULL DEFAULT 1,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS sessions (
    id uuid PRIMARY KEY,
    id_hash text NOT NULL,
    user_id uuid REFERENCES users (id),
    guest_id uuid,
    auth_strength text NOT NULL DEFAULT 'none',
    access_token_encrypted text,
    refresh_token_encrypted text,
    id_token_encrypted text,
    csrf_token_hash text,
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz,
    last_seen_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT sessions_id_hash_uq UNIQUE (id_hash),
    CONSTRAINT sessions_owner_chk CHECK (user_id IS NOT NULL OR guest_id IS NOT NULL)
);

CREATE INDEX IF NOT EXISTS sessions_expires_at_idx ON sessions (expires_at)
    WHERE revoked_at IS NULL;
CREATE INDEX IF NOT EXISTS sessions_user_id_idx ON sessions (user_id)
    WHERE user_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS audit_logs (
    id uuid PRIMARY KEY,
    actor_id uuid,
    tenant_id uuid,
    action text NOT NULL,
    resource_type text NOT NULL,
    resource_id text,
    result text NOT NULL,
    reason text,
    context_json jsonb NOT NULL DEFAULT '{}'::jsonb,
    correlation_id text,
    occurred_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS audit_logs_occurred_at_idx ON audit_logs (occurred_at DESC);
CREATE INDEX IF NOT EXISTS audit_logs_correlation_id_idx ON audit_logs (correlation_id)
    WHERE correlation_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS outbox_messages (
    id uuid PRIMARY KEY,
    aggregate_type text NOT NULL,
    aggregate_id text NOT NULL,
    event_type text NOT NULL,
    payload_json jsonb NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    published_at timestamptz,
    attempts int NOT NULL DEFAULT 0,
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    last_error text
);

CREATE INDEX IF NOT EXISTS outbox_messages_pending_idx
    ON outbox_messages (next_attempt_at)
    WHERE published_at IS NULL;

CREATE TABLE IF NOT EXISTS inbox_messages (
    consumer text NOT NULL,
    message_id text NOT NULL,
    processed_at timestamptz NOT NULL DEFAULT now(),
    result_hash text,
    PRIMARY KEY (consumer, message_id)
);
