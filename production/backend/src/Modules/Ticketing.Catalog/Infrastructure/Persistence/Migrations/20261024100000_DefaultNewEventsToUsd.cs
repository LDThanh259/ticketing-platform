using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ticketing.Catalog.Infrastructure.Persistence.Migrations;

/// <summary>
/// Changes only the default used when inserting new events. Existing currency values
/// stay untouched. Rollback restores the VND default for future inserts.
/// </summary>
public partial class DefaultNewEventsToUsd : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Currency",
            table: "events",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "USD",
            oldClrType: typeof(string),
            oldType: "character varying(10)",
            oldMaxLength: 10,
            oldDefaultValue: "VND");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Currency",
            table: "events",
            type: "character varying(10)",
            maxLength: 10,
            nullable: false,
            defaultValue: "VND",
            oldClrType: typeof(string),
            oldType: "character varying(10)",
            oldMaxLength: 10,
            oldDefaultValue: "USD");
    }
}
