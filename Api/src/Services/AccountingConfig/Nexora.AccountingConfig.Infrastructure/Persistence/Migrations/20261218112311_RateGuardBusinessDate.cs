using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.AccountingConfig.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// R-C2-a (Phase4_C3_Task_Plan.md V12): the rate-version guard compares with the company's business date that the application
    /// hands over in the transaction (<c>nexora.business_date</c>); without it (direct SQL) the database date stays the backstop.
    /// </summary>
    public partial class RateGuardBusinessDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION acctcfg.guard_tax_rate_version() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    business_date date := coalesce(nullif(current_setting('nexora.business_date', true), '')::date, current_date);
                BEGIN
                    IF OLD.effective_from <= business_date THEN
                        RAISE EXCEPTION 'tax.rate_in_effect: rate version % is in effect and cannot be changed or removed', OLD.id
                            USING ERRCODE = 'P0001';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION acctcfg.guard_tax_rate_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF OLD.effective_from <= current_date THEN
                        RAISE EXCEPTION 'tax.rate_in_effect: rate version % is in effect and cannot be changed or removed', OLD.id
                            USING ERRCODE = 'P0001';
                    END IF;
                    IF TG_OP = 'DELETE' THEN
                        RETURN OLD;
                    END IF;
                    RETURN NEW;
                END;
                $$;
                """);
        }
    }
}
