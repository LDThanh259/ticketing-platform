-- =============================================================================
-- Sprint 0 Spike Schema — V002: Seed test data
-- Generates: 1 show with reserved seats (1000) and GA buckets
-- =============================================================================

-- Fixed UUIDs for deterministic tests
DO $$
DECLARE
    v_show_id       UUID := '00000000-0000-0000-0000-000000000001';
    v_tt_standard   UUID := '00000000-0000-0000-0001-000000000001';
    v_tt_vip        UUID := '00000000-0000-0000-0001-000000000002';
    v_tt_standing   UUID := '00000000-0000-0000-0001-000000000003';
    v_row           TEXT;
    v_col           INT;
    v_seat_label    TEXT;
    i               INT;
BEGIN
    -- -------------------------------------------------------------------------
    -- Seed 1,000 reserved seats (rows A–T, 50 cols each)
    -- -------------------------------------------------------------------------
    FOR i IN 1..26 LOOP
        v_row := chr(64 + i); -- A=65
        EXIT WHEN i > 20;     -- rows A–T = 20 rows
        FOR v_col IN 1..50 LOOP
            v_seat_label := v_row || v_col::TEXT;
            INSERT INTO inventory_units (show_id, label, section, status)
            VALUES (v_show_id, v_seat_label, 'MAIN', 'AVAILABLE')
            ON CONFLICT DO NOTHING;
        END LOOP;
    END LOOP;

    -- -------------------------------------------------------------------------
    -- GA buckets
    -- -------------------------------------------------------------------------
    INSERT INTO inventory_buckets (show_id, ticket_type_id, ticket_type_name, sellable_capacity)
    VALUES
        (v_show_id, v_tt_standard, 'Standard GA', 500),
        (v_show_id, v_tt_vip,      'VIP GA',      100),
        (v_show_id, v_tt_standing, 'Standing GA', 1000)
    ON CONFLICT (show_id, ticket_type_id) DO NOTHING;

    RAISE NOTICE 'Seeded show % with reserved seats and GA buckets', v_show_id;
END $$;

-- Verify seed
DO $$
DECLARE
    v_unit_count    INT;
    v_bucket_count  INT;
BEGIN
    SELECT COUNT(*) INTO v_unit_count FROM inventory_units;
    SELECT COUNT(*) INTO v_bucket_count FROM inventory_buckets;
    RAISE NOTICE 'inventory_units: %, inventory_buckets: %', v_unit_count, v_bucket_count;
END $$;
