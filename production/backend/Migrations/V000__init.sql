-- Placeholder initial migration for Sprint 01 foundation
-- Add tables for identity/session/audit/outbox as needed. Apply using your preferred migration tool (dotnet-ef, Flyway, or raw psql).

-- Example skeleton (adjust types for your DB):
-- CREATE TABLE IF NOT EXISTS identity_users (
--   id uuid PRIMARY KEY,
--   username text NOT NULL,
--   created_at timestamptz NOT NULL DEFAULT now()
-- );

-- CREATE TABLE IF NOT EXISTS outbox_events (
--   id uuid PRIMARY KEY,
--   topic text NOT NULL,
--   payload jsonb NOT NULL,
--   published boolean NOT NULL DEFAULT false,
--   attempts int NOT NULL DEFAULT 0,
--   created_at timestamptz NOT NULL DEFAULT now()
-- );
