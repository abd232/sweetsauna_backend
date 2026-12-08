using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class CustomerAddresses : Migration
    {
        /// <inheritdoc />
        // Edited by hand: the generated version dropped customers.address FIRST, which would lose every address.
        // Order here: 1) create the new table  2) copy each customer's address in as their main address  3) drop the old column.
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_addresses",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    customer_id = table.Column<long>(type: "bigint", nullable: false),
                    label = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    text = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_addresses_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_addresses_customer_id",
                table: "customer_addresses",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_addresses_one_default",
                table: "customer_addresses",
                column: "customer_id",
                unique: true,
                filter: "is_default");

            // 2) Every existing address becomes that customer's main address, labelled "الرئيسي".
            migrationBuilder.Sql("""
                INSERT INTO customer_addresses (customer_id, label, text, is_default, created_at, updated_at)
                SELECT id, 'الرئيسي', address, true, now(), now()
                FROM customers
                WHERE btrim(address) <> '';
                """);

            // 3) Now the old column can go.
            migrationBuilder.DropColumn(
                name: "address",
                table: "customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "customers",
                type: "character varying(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "");

            // Put each customer's main address back into the old column before the table is dropped.
            migrationBuilder.Sql("""
                UPDATE customers c
                SET address = a.text
                FROM customer_addresses a
                WHERE a.customer_id = c.id AND a.is_default;
                """);

            migrationBuilder.DropTable(
                name: "customer_addresses");
        }
    }
}
