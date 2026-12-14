using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoodPricePos.Api.Migrations;

/// <inheritdoc />
public partial class _20261129185205_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Sales",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OccurredUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Total = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Sales", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "StockItems",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Barcode = table.Column<string>(type: "nvarchar(450)", nullable: true),
                InternalSku = table.Column<string>(type: "nvarchar(450)", nullable: false),
                Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Category = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CostPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                SellPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                QuantityOnHand = table.Column<int>(type: "int", nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                LastMovementUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockItems", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "SaleLines",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SaleId = table.Column<int>(type: "int", nullable: false),
                StockItemId = table.Column<int>(type: "int", nullable: false),
                Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Quantity = table.Column<int>(type: "int", nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SaleLines", x => x.Id);
                table.ForeignKey(
                    name: "FK_SaleLines_Sales_SaleId",
                    column: x => x.SaleId,
                    principalTable: "Sales",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "StockMovements",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                StockItemId = table.Column<int>(type: "int", nullable: false),
                Delta = table.Column<int>(type: "int", nullable: false),
                Reason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                SourceDevice = table.Column<string>(type: "nvarchar(max)", nullable: true),
                CaptureId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                OccurredUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StockMovements", x => x.Id);
                table.ForeignKey(
                    name: "FK_StockMovements_StockItems_StockItemId",
                    column: x => x.StockItemId,
                    principalTable: "StockItems",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SaleLines_SaleId",
            table: "SaleLines",
            column: "SaleId");

        migrationBuilder.CreateIndex(
            name: "IX_StockItems_Barcode",
            table: "StockItems",
            column: "Barcode",
            unique: true,
            filter: "[Barcode] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockItems_InternalSku",
            table: "StockItems",
            column: "InternalSku",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StockMovements_CaptureId",
            table: "StockMovements",
            column: "CaptureId",
            unique: true,
            filter: "[CaptureId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_StockMovements_StockItemId",
            table: "StockMovements",
            column: "StockItemId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SaleLines");

        migrationBuilder.DropTable(
            name: "StockMovements");

        migrationBuilder.DropTable(
            name: "Sales");

        migrationBuilder.DropTable(
            name: "StockItems");
    }
}
