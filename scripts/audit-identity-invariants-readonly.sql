-- Run only after manually confirming the connection points at the intended database.
-- This script opens a repeatable, read-only transaction and performs SELECTs only.
BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;

-- Role assignments whose stored scope does not match the role catalog.
SELECT
    ur.user_id,
    ur.role_id,
    r.name AS role_name,
    r.scope AS role_scope,
    ur.org_id,
    'role assignment scope mismatch' AS issue
FROM user_roles ur
JOIN roles r ON r.id = ur.role_id
WHERE (r.scope = 'global' AND ur.org_id IS NOT NULL)
   OR (r.scope = 'organization' AND ur.org_id IS NULL)
   OR r.scope NOT IN ('global', 'organization')
ORDER BY r.name, ur.user_id, ur.org_id;

-- Direct permission assignments whose stored scope does not match the permission catalog.
-- The existing "both" permission scope is valid at either scope.
SELECT
    up.user_id,
    up.permission_id,
    p.key AS permission_key,
    p.scope AS permission_scope,
    up.org_id,
    up.effect,
    'permission assignment scope mismatch' AS issue
FROM user_permissions up
JOIN permissions p ON p.id = up.permission_id
WHERE (p.scope = 'global' AND up.org_id IS NOT NULL)
   OR (p.scope = 'organization' AND up.org_id IS NULL)
   OR p.scope NOT IN ('global', 'organization', 'both')
ORDER BY p.key, up.user_id, up.org_id;

-- Active organizations must retain an active account with active membership,
-- org_owner role, and an effective identity.roles.manage.org permission.
-- Any direct deny at the organization scope wins over role grants and direct allows.
SELECT
    o.id AS organization_id,
    o.display_name,
    o.status AS organization_status,
    'no valid active owner' AS issue
FROM organizations o
WHERE o.status = 'active'
  AND NOT EXISTS (
      SELECT 1
      FROM organization_members m
      JOIN users u ON u.id = m.user_id AND u.status = 'active'
      JOIN user_roles owner_assignment ON owner_assignment.user_id = m.user_id AND owner_assignment.org_id = m.org_id
      JOIN roles owner_role ON owner_role.id = owner_assignment.role_id
          AND owner_role.name = 'org_owner' AND owner_role.scope = 'organization'
      WHERE m.org_id = o.id
        AND m.status = 'active'
        AND (
            EXISTS (
                SELECT 1
                FROM user_roles ur
                JOIN roles grant_role ON grant_role.id = ur.role_id AND grant_role.scope = 'organization'
                JOIN role_permissions rp ON rp.role_id = ur.role_id
                JOIN permissions p ON p.id = rp.permission_id AND p.key = 'identity.roles.manage.org'
                    AND p.scope IN ('organization', 'both')
                WHERE ur.user_id = m.user_id AND ur.org_id = m.org_id
            )
            OR EXISTS (
                SELECT 1
                FROM user_permissions up
                JOIN permissions p ON p.id = up.permission_id AND p.key = 'identity.roles.manage.org'
                    AND p.scope IN ('organization', 'both')
                WHERE up.user_id = m.user_id AND up.org_id = m.org_id AND up.effect = 'allow'
            )
        )
        AND NOT EXISTS (
            SELECT 1
            FROM user_permissions up
            JOIN permissions p ON p.id = up.permission_id AND p.key = 'identity.roles.manage.org'
                AND p.scope IN ('organization', 'both')
            WHERE up.user_id = m.user_id AND up.org_id = m.org_id AND up.effect = 'deny'
        )
  )
ORDER BY o.display_name, o.id;

-- Left memberships with old organization-scoped role/permission assignments.
-- These rows should be cleared before adding the user again; assignments from other
-- organizations and global scope are intentionally not included here.
SELECT
    m.org_id AS organization_id,
    m.user_id,
    m.status AS membership_status,
    ur.role_id,
    r.name AS role_name,
    up.permission_id,
    p.key AS permission_key,
    up.effect,
    'left membership retains organization assignment' AS issue
FROM organization_members m
LEFT JOIN user_roles ur ON ur.user_id = m.user_id AND ur.org_id = m.org_id
LEFT JOIN roles r ON r.id = ur.role_id
LEFT JOIN user_permissions up ON up.user_id = m.user_id AND up.org_id = m.org_id
LEFT JOIN permissions p ON p.id = up.permission_id
WHERE m.status = 'left'
  AND (ur.role_id IS NOT NULL OR up.permission_id IS NOT NULL)
ORDER BY m.org_id, m.user_id, r.name, p.key;

COMMIT;
