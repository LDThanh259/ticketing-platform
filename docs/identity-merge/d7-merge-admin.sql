-- ============================================================================
-- SCRIPT XỬ LÝ BLOCKER D7: GỘP TÀI KHOẢN ADMIN BOOTSTRAP VỀ CREDENTIALS ADMIN
-- Source ID: 80401fad-676b-45f5-b40e-f88b0bdc7474 (Bootstrap Admin - public only)
-- Target ID: aad13165-7116-4ab5-a009-0de42b3c5785 (Credentials Admin - auth + public)
-- ============================================================================

BEGIN TRANSACTION;
SET statement_timeout = '30s';
SET lock_timeout = '2s';

DO $$
DECLARE
    v_source_id uuid := '80401fad-676b-45f5-b40e-f88b0bdc7474';
    v_target_id uuid := 'aad13165-7116-4ab5-a009-0de42b3c5785';
    v_source_str text := '80401fad-676b-45f5-b40e-f88b0bdc7474';
    v_target_str text := 'aad13165-7116-4ab5-a009-0de42b3c5785';
    v_source_compact text := '80401fad676b45f5b40ef88b0bdc7474';
    v_target_compact text := 'aad1316571164ab5a0090de42b3c5785';
    v_exists_source boolean;
    v_exists_target boolean;
BEGIN
    SELECT EXISTS (SELECT 1 FROM public.users WHERE id = v_source_id) INTO v_exists_source;
    SELECT EXISTS (SELECT 1 FROM public.users WHERE id = v_target_id) INTO v_exists_target;

    IF v_exists_source AND v_exists_target THEN
        RAISE NOTICE 'Bắt đầu chuyển giao dữ liệu từ User % sang User %...', v_source_id, v_target_id;

        -- 1. Xử lý organization_members: Xóa bản ghi trùng lặp ở source
        DELETE FROM public.organization_members om_src
        WHERE om_src.user_id = v_source_id
          AND EXISTS (
              SELECT 1 FROM public.organization_members om_dst
              WHERE om_dst.user_id = v_target_id
                AND om_dst.org_id = om_src.org_id
          );

        UPDATE public.organization_members
        SET user_id = v_target_id
        WHERE user_id = v_source_id;

        -- 2. Xử lý user_roles: Xóa role trùng lặp ở source
        DELETE FROM public.user_roles ur_src
        WHERE ur_src.user_id = v_source_id
          AND EXISTS (
              SELECT 1 FROM public.user_roles ur_dst
              WHERE ur_dst.user_id = v_target_id
                AND ur_dst.role_id = ur_src.role_id
                AND (ur_dst.org_id = ur_src.org_id OR (ur_dst.org_id IS NULL AND ur_src.org_id IS NULL))
          );

        UPDATE public.user_roles
        SET user_id = v_target_id
        WHERE user_id = v_source_id;

        -- 3. Xử lý user_permissions: Xóa permission trùng lặp ở source
        DELETE FROM public.user_permissions up_src
        WHERE up_src.user_id = v_source_id
          AND EXISTS (
              SELECT 1 FROM public.user_permissions up_dst
              WHERE up_dst.user_id = v_target_id
                AND up_dst.permission_id = up_src.permission_id
                AND (up_dst.org_id = up_src.org_id OR (up_dst.org_id IS NULL AND up_src.org_id IS NULL))
          );

        UPDATE public.user_permissions
        SET user_id = v_target_id
        WHERE user_id = v_source_id;

        -- 4. Chuyển giao người gán (assigned_by) trong user_roles và user_permissions
        UPDATE public.user_roles SET assigned_by = v_target_id WHERE assigned_by = v_source_id;
        UPDATE public.user_permissions SET assigned_by = v_target_id WHERE assigned_by = v_source_id;

        -- 5. Chuyển giao Audit Logs (cả actor_user_id và target_id dạng chuỗi)
        UPDATE public.audit_logs SET actor_user_id = v_target_id WHERE actor_user_id = v_source_id;
        UPDATE public.audit_logs SET target_id = v_target_compact WHERE target_id = v_source_compact;

        -- 6. Chuyển giao Sessions
        UPDATE public.sessions SET user_id = v_target_id WHERE user_id = v_source_id;

        -- 7. Chuyển giao các tham chiếu ngoài module (Catalog/Payment/Orders)
        UPDATE public.fee_policies SET "CreatedBy" = v_target_id WHERE "CreatedBy" = v_source_id;
        UPDATE public.fee_policies SET "PublishedBy" = v_target_id WHERE "PublishedBy" = v_source_id;
        UPDATE public.orders SET "PayoutReconciledBy" = v_target_id WHERE "PayoutReconciledBy" = v_source_id;
        UPDATE public.payment_exceptions SET "ManualReviewAcknowledgedBy" = v_target_str WHERE "ManualReviewAcknowledgedBy" = v_source_str;

        -- 8. Xóa an toàn tài khoản Bootstrap Admin khỏi public.users
        DELETE FROM public.users WHERE id = v_source_id;

        RAISE NOTICE 'Đã giải quyết thành công Blocker D7! Tài khoản % đã được gộp và xóa.', v_source_id;
    ELSIF NOT v_exists_source THEN
        RAISE NOTICE 'Tài khoản nguồn % không tồn tại (đã được xử lý trước đó). Bỏ qua.', v_source_id;
    ELSE
        RAISE EXCEPTION 'LỖI NGHIÊM TRỌNG: Không tìm thấy tài khoản đích có credentials %!', v_target_id;
    END IF;
END $$;

COMMIT;
