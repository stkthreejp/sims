using SIMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SIMS.Infrastructure.Migrations
{
    [DbContext(typeof(ApplicationDbContext))]
    [Migration("20260608000000_Accounting_InvoiceReceiptSequences")]
    public partial class Accounting_InvoiceReceiptSequences : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS invoice_number_seq;");
            migrationBuilder.Sql(@"
                DO $$
                DECLARE max_seq INTEGER;
                BEGIN
                    SELECT COALESCE(MAX(CAST(SPLIT_PART(""InvoiceNumber"", '-', 3) AS INTEGER)), 0)
                    INTO max_seq FROM invoices WHERE ""InvoiceNumber"" ~ '^INV-[0-9]+-[0-9]+$' AND ""InvoiceNumber"" LIKE 'INV-%-%';
                    IF max_seq > 0 THEN
                        PERFORM setval('invoice_number_seq', max_seq);
                    END IF;
                END;
                $$;
            ");

            migrationBuilder.Sql("CREATE SEQUENCE IF NOT EXISTS receipt_number_seq;");
            migrationBuilder.Sql(@"
                DO $$
                DECLARE max_seq INTEGER;
                BEGIN
                    SELECT COALESCE(MAX(CAST(SPLIT_PART(""ReceiptNumber"", '-', 3) AS INTEGER)), 0)
                    INTO max_seq FROM receipts WHERE ""ReceiptNumber"" ~ '^RCT-[0-9]+-[0-9]+$' AND ""ReceiptNumber"" LIKE 'RCT-%-%';
                    IF max_seq > 0 THEN
                        PERFORM setval('receipt_number_seq', max_seq);
                    END IF;
                END;
                $$;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SEQUENCE IF EXISTS invoice_number_seq;");
            migrationBuilder.Sql("DROP SEQUENCE IF EXISTS receipt_number_seq;");
        }
    }
}
