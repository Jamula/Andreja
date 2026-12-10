using Andreja.Adapters.PostgreSql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andreja.Adapters.PostgreSql.Migrations;

[DbContext(typeof(AndrejaIdentityDbContext))]
[Migration("20261208152225_ExpandOpenLoopsTaskDetails")]
public sealed class ExpandOpenLoopsTaskDetails : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Details",
            schema: "open_loops",
            table: "tasks",
            type: "character varying(40000)",
            maxLength: 40000,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(4000)",
            oldMaxLength: 4000,
            oldNullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "Details",
            schema: "open_loops",
            table: "tasks",
            type: "character varying(4000)",
            maxLength: 4000,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "character varying(40000)",
            oldMaxLength: 40000,
            oldNullable: true);
    }
}
