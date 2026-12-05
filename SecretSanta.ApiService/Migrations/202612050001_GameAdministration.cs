using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecretSanta.ApiService.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("202612050001_GameAdministration")]
public sealed class GameAdministration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "AutoStartAt", table: "Games", type: "timestamp with time zone", nullable: true);
        migrationBuilder.AddColumn<bool>(
            name: "IsAdmin", table: "Users", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.AddColumn<bool>(
            name: "IsBlocked", table: "Users", type: "boolean", nullable: false, defaultValue: false);
        migrationBuilder.CreateIndex(
            name: "IX_Games_IsDrawn_AutoStartAt", table: "Games", columns: new[] { "IsDrawn", "AutoStartAt" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Games_IsDrawn_AutoStartAt", table: "Games");
        migrationBuilder.DropColumn(name: "AutoStartAt", table: "Games");
        migrationBuilder.DropColumn(name: "IsAdmin", table: "Users");
        migrationBuilder.DropColumn(name: "IsBlocked", table: "Users");
    }
}
