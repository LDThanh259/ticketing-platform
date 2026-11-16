-- Reports organizations that do not have an active org_owner account.
-- A valid owner must have an active membership, the organization-scoped
-- org_owner role, and an active user account. Disabled organizations are
-- included so legacy data can be reviewed before owner recovery.
SELECT
    o.id AS organization_id,
    o.display_name,
    o.status AS organization_status
FROM organizations o
WHERE NOT EXISTS (
    SELECT 1
    FROM organization_members m
    JOIN users u ON u.id = m.user_id AND u.status = 'active'
    JOIN user_roles ur ON ur.user_id = m.user_id AND ur.org_id = m.org_id
    JOIN roles r ON r.id = ur.role_id
    WHERE m.org_id = o.id
      AND m.status = 'active'
      AND r.name = 'org_owner'
      AND r.scope = 'organization'
)
ORDER BY o.display_name, o.id;
