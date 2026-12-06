using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HomeBuild.Api.Migrations.ExtrasDb;

/// <inheritdoc />
public partial class _20261206172339_AddBaskets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "baskets",
            schema: "extras",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reservation_id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                buyer_id = table.Column<Guid>(type: "uuid", nullable: false),
                development_id = table.Column<Guid>(type: "uuid", nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                notice = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                checkout_attempt = table.Column<int>(type: "integer", nullable: false),
                session_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                checkout_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                checkout_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_baskets", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "orders",
            schema: "extras",
            columns: table => new
            {
                session_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                basket_id = table.Column<Guid>(type: "uuid", nullable: false),
                unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                amount_minor = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                payment_intent_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                refund_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                refunded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_orders", x => x.session_id);
            });

        migrationBuilder.CreateTable(
            name: "basket_items",
            schema: "extras",
            columns: table => new
            {
                basket_id = table.Column<Guid>(type: "uuid", nullable: false),
                extra_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_basket_items", x => new { x.basket_id, x.extra_id });
                table.ForeignKey(
                    name: "fk_basket_items_baskets_basket_id",
                    column: x => x.basket_id,
                    principalSchema: "extras",
                    principalTable: "baskets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "order_lines",
            schema: "extras",
            columns: table => new
            {
                session_id = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                extra_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                quantity = table.Column<int>(type: "integer", nullable: false),
                unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "NULLIF(current_setting('app.tenant_id', true), '')::uuid")
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_lines", x => new { x.session_id, x.extra_id });
                table.ForeignKey(
                    name: "fk_order_lines_orders_session_id",
                    column: x => x.session_id,
                    principalSchema: "extras",
                    principalTable: "orders",
                    principalColumn: "session_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_baskets_reservation_id",
            schema: "extras",
            table: "baskets",
            column: "reservation_id",
            unique: true,
            filter: "state <> 'Paid'");

        migrationBuilder.CreateIndex(
            name: "ix_baskets_session_id",
            schema: "extras",
            table: "baskets",
            column: "session_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_baskets_tenant_id",
            schema: "extras",
            table: "baskets",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_orders_basket_id",
            schema: "extras",
            table: "orders",
            column: "basket_id");

        migrationBuilder.CreateIndex(
            name: "ix_orders_tenant_id",
            schema: "extras",
            table: "orders",
            column: "tenant_id");

        migrationBuilder.CreateIndex(
            name: "ix_orders_unit_id",
            schema: "extras",
            table: "orders",
            column: "unit_id");

        // C10 Lab 2: the new tables get the same grants (default privileges cover them; explicit for clarity) and tenant isolation.
        migrationBuilder.Sql("GRANT SELECT, INSERT, UPDATE, DELETE ON extras.baskets, extras.basket_items, extras.orders, extras.order_lines TO homebuild_app;");
        foreach (var rls in new[] { "baskets", "basket_items", "orders", "order_lines" })
        {
            migrationBuilder.Sql($"ALTER TABLE extras.{rls} ENABLE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"ALTER TABLE extras.{rls} FORCE ROW LEVEL SECURITY;");
            migrationBuilder.Sql($"CREATE POLICY tenant_isolation ON extras.{rls} USING (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid) WITH CHECK (tenant_id = NULLIF(current_setting('app.tenant_id', true), '')::uuid);");
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "basket_items",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "order_lines",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "baskets",
            schema: "extras");

        migrationBuilder.DropTable(
            name: "orders",
            schema: "extras");
    }
}
