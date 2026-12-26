using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ToroSquad.Bot.Migrations
{
    /// <inheritdoc />
    public partial class UpdatesNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProviderState",
                table: "updates_source_state",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlanCard",
                table: "updates_delivery",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Drops exactly these columns in place; EF's own SQLite drop would rebuild both tables.
            migrationBuilder.Sql("ALTER TABLE updates_source_state DROP COLUMN ProviderState;");
            migrationBuilder.Sql("ALTER TABLE updates_delivery DROP COLUMN PlanCard;");
        }
    }
}
