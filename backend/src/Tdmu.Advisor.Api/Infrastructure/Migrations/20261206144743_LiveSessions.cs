using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tdmu.Advisor.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LiveSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "live_session",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    bat_dau = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ket_thuc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    so_giay = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_live_session", x => x.id);
                    table.ForeignKey(
                        name: "fk_live_session_conversation_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "conversation",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_live_session_bat_dau",
                table: "live_session",
                column: "bat_dau");

            migrationBuilder.CreateIndex(
                name: "ix_live_session_conversation_id",
                table: "live_session",
                column: "conversation_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "live_session");
        }
    }
}
