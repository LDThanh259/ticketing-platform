using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Ticketing.Identity.Infrastructure.Persistence.Auth;

#nullable disable

namespace Ticketing.Identity.Infrastructure.Persistence.Auth.Migrations;

/// <summary>
/// Chuyển 4 bảng OpenIddict sang schema `auth` (chủ sở hữu: AuthDbContext).
///
/// - DB trắng: chỉ tạo schema + bảng trong `auth`.
/// - DB hiện có (OpenIddict còn nằm ở `identity`): copy dữ liệu sang `auth` rồi mới
///   drop bản cũ, giữ nguyên Id/ClientId/RefreshToken/AuthorizationId và khoá ngoại.
/// - Nếu bảng nguồn và đích cùng tồn tại mà đích đã có dữ liệu, migration DỪNG để
///   không ghi đè; operator phải xử lý xung đột trước khi chạy lại.
/// </summary>
[DbContext(typeof(AuthDbContext))]
[Migration("20261118100000_MoveOpenIddictToAuthSchema")]
public partial class MoveOpenIddictToAuthSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE SCHEMA IF NOT EXISTS auth;

            CREATE TABLE IF NOT EXISTS auth.openiddict_applications (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationType" character varying(50),
                "ClientId" character varying(100),
                "ClientSecret" text,
                "ClientType" character varying(50),
                "ConcurrencyToken" character varying(50),
                "ConsentType" character varying(50),
                "DisplayName" text,
                "DisplayNames" text,
                "JsonWebKeySet" text,
                "Permissions" text,
                "PostLogoutRedirectUris" text,
                "Properties" text,
                "RedirectUris" text,
                "Requirements" text,
                "Settings" text
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_openiddict_applications_ClientId"
                ON auth.openiddict_applications ("ClientId");

            CREATE TABLE IF NOT EXISTS auth.openiddict_authorizations (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationId" uuid REFERENCES auth.openiddict_applications("Id"),
                "ConcurrencyToken" character varying(50),
                "CreationDate" timestamp with time zone,
                "Properties" text,
                "Scopes" text,
                "Status" character varying(50),
                "Subject" character varying(400),
                "Type" character varying(50)
            );
            CREATE INDEX IF NOT EXISTS "IX_openiddict_authorizations_ApplicationId_Status_Subject_Type"
                ON auth.openiddict_authorizations ("ApplicationId", "Status", "Subject", "Type");

            CREATE TABLE IF NOT EXISTS auth.openiddict_scopes (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ConcurrencyToken" character varying(50),
                "Description" text,
                "Descriptions" text,
                "DisplayName" text,
                "DisplayNames" text,
                "Name" character varying(200),
                "Properties" text,
                "Resources" text
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_openiddict_scopes_Name" ON auth.openiddict_scopes ("Name");

            CREATE TABLE IF NOT EXISTS auth.openiddict_tokens (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationId" uuid REFERENCES auth.openiddict_applications("Id"),
                "AuthorizationId" uuid REFERENCES auth.openiddict_authorizations("Id"),
                "ConcurrencyToken" character varying(50),
                "CreationDate" timestamp with time zone,
                "ExpirationDate" timestamp with time zone,
                "Payload" text,
                "Properties" text,
                "RedemptionDate" timestamp with time zone,
                "ReferenceId" character varying(100),
                "Status" character varying(50),
                "Subject" character varying(400),
                "Type" character varying(50)
            );
            CREATE INDEX IF NOT EXISTS "IX_openiddict_tokens_ApplicationId_Status_Subject_Type"
                ON auth.openiddict_tokens ("ApplicationId", "Status", "Subject", "Type");
            CREATE INDEX IF NOT EXISTS "IX_openiddict_tokens_AuthorizationId"
                ON auth.openiddict_tokens ("AuthorizationId");
            CREATE INDEX IF NOT EXISTS "IX_openiddict_tokens_ReferenceId" ON auth.openiddict_tokens ("ReferenceId");

            DO $$
            DECLARE
                legacy_count bigint;
                target_count bigint;
            BEGIN
                IF to_regclass('identity.openiddict_applications') IS NULL THEN
                    RAISE NOTICE 'No legacy identity.openiddict_* tables - fresh database, nothing to move.';
                    RETURN;
                END IF;

                SELECT COUNT(*) INTO target_count FROM auth.openiddict_applications;
                IF target_count > 0 THEN
                    SELECT COUNT(*) INTO legacy_count FROM identity.openiddict_applications;
                    IF legacy_count > 0 THEN
                        RAISE EXCEPTION
                            'Both identity.openiddict_applications (%) and auth.openiddict_applications (%) contain rows. Refusing to merge - resolve the conflict manually.',
                            legacy_count, target_count;
                    END IF;
                END IF;

                INSERT INTO auth.openiddict_applications SELECT * FROM identity.openiddict_applications
                    ON CONFLICT ("Id") DO NOTHING;
                INSERT INTO auth.openiddict_scopes SELECT * FROM identity.openiddict_scopes
                    ON CONFLICT ("Id") DO NOTHING;
                INSERT INTO auth.openiddict_authorizations SELECT * FROM identity.openiddict_authorizations
                    ON CONFLICT ("Id") DO NOTHING;
                INSERT INTO auth.openiddict_tokens SELECT * FROM identity.openiddict_tokens
                    ON CONFLICT ("Id") DO NOTHING;

                DROP TABLE IF EXISTS identity.openiddict_tokens;
                DROP TABLE IF EXISTS identity.openiddict_authorizations;
                DROP TABLE IF EXISTS identity.openiddict_scopes;
                DROP TABLE IF EXISTS identity.openiddict_applications;
            END $$;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE IF NOT EXISTS identity.openiddict_applications (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationType" character varying(50),
                "ClientId" character varying(100),
                "ClientSecret" text,
                "ClientType" character varying(50),
                "ConcurrencyToken" character varying(50),
                "ConsentType" character varying(50),
                "DisplayName" text,
                "DisplayNames" text,
                "JsonWebKeySet" text,
                "Permissions" text,
                "PostLogoutRedirectUris" text,
                "Properties" text,
                "RedirectUris" text,
                "Requirements" text,
                "Settings" text
            );
            CREATE TABLE IF NOT EXISTS identity.openiddict_scopes (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ConcurrencyToken" character varying(50),
                "Description" text,
                "Descriptions" text,
                "DisplayName" text,
                "DisplayNames" text,
                "Name" character varying(200),
                "Properties" text,
                "Resources" text
            );
            CREATE TABLE IF NOT EXISTS identity.openiddict_authorizations (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationId" uuid REFERENCES identity.openiddict_applications("Id"),
                "ConcurrencyToken" character varying(50),
                "CreationDate" timestamp with time zone,
                "Properties" text,
                "Scopes" text,
                "Status" character varying(50),
                "Subject" character varying(400),
                "Type" character varying(50)
            );
            CREATE TABLE IF NOT EXISTS identity.openiddict_tokens (
                "Id" uuid NOT NULL PRIMARY KEY,
                "ApplicationId" uuid REFERENCES identity.openiddict_applications("Id"),
                "AuthorizationId" uuid REFERENCES identity.openiddict_authorizations("Id"),
                "ConcurrencyToken" character varying(50),
                "CreationDate" timestamp with time zone,
                "ExpirationDate" timestamp with time zone,
                "Payload" text,
                "Properties" text,
                "RedemptionDate" timestamp with time zone,
                "ReferenceId" character varying(100),
                "Status" character varying(50),
                "Subject" character varying(400),
                "Type" character varying(50)
            );

            INSERT INTO identity.openiddict_applications SELECT * FROM auth.openiddict_applications
                ON CONFLICT ("Id") DO NOTHING;
            INSERT INTO identity.openiddict_scopes SELECT * FROM auth.openiddict_scopes
                ON CONFLICT ("Id") DO NOTHING;
            INSERT INTO identity.openiddict_authorizations SELECT * FROM auth.openiddict_authorizations
                ON CONFLICT ("Id") DO NOTHING;
            INSERT INTO identity.openiddict_tokens SELECT * FROM auth.openiddict_tokens
                ON CONFLICT ("Id") DO NOTHING;

            DROP TABLE IF EXISTS auth.openiddict_tokens;
            DROP TABLE IF EXISTS auth.openiddict_authorizations;
            DROP TABLE IF EXISTS auth.openiddict_scopes;
            DROP TABLE IF EXISTS auth.openiddict_applications;
            """);
    }
}