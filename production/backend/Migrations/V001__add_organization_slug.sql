-- Sprint 01 rollback rehearsal: additive, backward-compatible schema change.
-- Old application releases do not read/write this column, so they can keep running
-- after this migration has been applied and the code is rolled back.

ALTER TABLE organizations ADD COLUMN IF NOT EXISTS slug text;

CREATE UNIQUE INDEX IF NOT EXISTS organizations_slug_uq
    ON organizations (slug)
    WHERE slug IS NOT NULL;