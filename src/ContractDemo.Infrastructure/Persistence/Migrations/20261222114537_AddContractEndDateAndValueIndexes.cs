using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ContractDemo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddContractEndDateAndValueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Contracts_OrganizationId_EndDate",
                table: "Contracts",
                columns: new[] { "OrganizationId", "EndDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_OrganizationId_Value",
                table: "Contracts",
                columns: new[] { "OrganizationId", "Value" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Contracts_OrganizationId_EndDate",
                table: "Contracts");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_OrganizationId_Value",
                table: "Contracts");
        }
    }
}
