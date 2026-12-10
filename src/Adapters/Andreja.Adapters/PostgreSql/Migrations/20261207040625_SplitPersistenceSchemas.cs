using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Andreja.Adapters.PostgreSql.Migrations;

/// <inheritdoc />
public partial class SplitPersistenceSchemas : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "control_plane");

        migrationBuilder.RenameTable(
            name: "proposals",
            schema: "open_loops",
            newName: "proposals",
            newSchema: "control_plane");

        migrationBuilder.RenameTable(
            name: "proposal_receipts",
            schema: "open_loops",
            newName: "proposal_receipts",
            newSchema: "control_plane");

        migrationBuilder.RenameTable(
            name: "proposal_audit",
            schema: "open_loops",
            newName: "proposal_audit",
            newSchema: "control_plane");

        migrationBuilder.RenameTable(
            name: "application_imports",
            schema: "portability",
            newName: "application_imports",
            newSchema: "control_plane");

        migrationBuilder.DropSchema(
            name: "portability");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        throw new NotSupportedException(
            "The persistence-schema split is forward-only.");
    }
}
