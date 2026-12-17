using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinanceApp.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReferentialIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // NOT VALID: new rows are checked at once, while rows already in the database are left as they are.
            // deploy/release/validar-chaves.sql validates them after the orphans are counted and cleaned (D-08).
            migrationBuilder.CreateIndex(
                name: "IX_transactions_AccountId",
                table: "transactions",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_transactions_DestinationAccountId",
                table: "transactions",
                column: "DestinationAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_transactions_ExpenseCategoryId",
                table: "transactions",
                column: "ExpenseCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_transactions_IncomeCategoryId",
                table: "transactions",
                column: "IncomeCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_transactions_RecurringTransactionId",
                table: "transactions",
                column: "RecurringTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_recurring_transactions_AccountId",
                table: "recurring_transactions",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_recurring_transactions_ExpenseCategoryId",
                table: "recurring_transactions",
                column: "ExpenseCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_recurring_transactions_IncomeCategoryId",
                table: "recurring_transactions",
                column: "IncomeCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_recurring_transaction_runs_GeneratedTransactionId",
                table: "recurring_transaction_runs",
                column: "GeneratedTransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_investments_AccountId",
                table: "investments",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_investment_snapshots_InvestmentId",
                table: "investment_snapshots",
                column: "InvestmentId");

            migrationBuilder.CreateIndex(
                name: "IX_balance_snapshots_AccountId",
                table: "balance_snapshots",
                column: "AccountId");

            migrationBuilder.Sql("""ALTER TABLE "balance_snapshots" ADD CONSTRAINT "FK_balance_snapshots_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES "accounts" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "investment_snapshots" ADD CONSTRAINT "FK_investment_snapshots_investments_InvestmentId" FOREIGN KEY ("InvestmentId") REFERENCES "investments" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "investments" ADD CONSTRAINT "FK_investments_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES "accounts" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "recurring_transaction_runs" ADD CONSTRAINT "FK_recurring_transaction_runs_recurring_transactions_Recurring~" FOREIGN KEY ("RecurringTransactionId") REFERENCES "recurring_transactions" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "recurring_transaction_runs" ADD CONSTRAINT "FK_recurring_transaction_runs_transactions_GeneratedTransactio~" FOREIGN KEY ("GeneratedTransactionId") REFERENCES "transactions" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "recurring_transactions" ADD CONSTRAINT "FK_recurring_transactions_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES "accounts" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "recurring_transactions" ADD CONSTRAINT "FK_recurring_transactions_expense_categories_ExpenseCategoryId" FOREIGN KEY ("ExpenseCategoryId") REFERENCES "expense_categories" ("Id") ON DELETE SET NULL NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "recurring_transactions" ADD CONSTRAINT "FK_recurring_transactions_income_categories_IncomeCategoryId" FOREIGN KEY ("IncomeCategoryId") REFERENCES "income_categories" ("Id") ON DELETE SET NULL NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_accounts_AccountId" FOREIGN KEY ("AccountId") REFERENCES "accounts" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_accounts_DestinationAccountId" FOREIGN KEY ("DestinationAccountId") REFERENCES "accounts" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_expense_categories_ExpenseCategoryId" FOREIGN KEY ("ExpenseCategoryId") REFERENCES "expense_categories" ("Id") ON DELETE SET NULL NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_income_categories_IncomeCategoryId" FOREIGN KEY ("IncomeCategoryId") REFERENCES "income_categories" ("Id") ON DELETE SET NULL NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_investments_InvestmentId" FOREIGN KEY ("InvestmentId") REFERENCES "investments" ("Id") ON DELETE RESTRICT NOT VALID;""");

            migrationBuilder.Sql("""ALTER TABLE "transactions" ADD CONSTRAINT "FK_transactions_recurring_transactions_RecurringTransactionId" FOREIGN KEY ("RecurringTransactionId") REFERENCES "recurring_transactions" ("Id") ON DELETE RESTRICT NOT VALID;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_balance_snapshots_accounts_AccountId",
                table: "balance_snapshots");

            migrationBuilder.DropForeignKey(
                name: "FK_investment_snapshots_investments_InvestmentId",
                table: "investment_snapshots");

            migrationBuilder.DropForeignKey(
                name: "FK_investments_accounts_AccountId",
                table: "investments");

            migrationBuilder.DropForeignKey(
                name: "FK_recurring_transaction_runs_recurring_transactions_Recurring~",
                table: "recurring_transaction_runs");

            migrationBuilder.DropForeignKey(
                name: "FK_recurring_transaction_runs_transactions_GeneratedTransactio~",
                table: "recurring_transaction_runs");

            migrationBuilder.DropForeignKey(
                name: "FK_recurring_transactions_accounts_AccountId",
                table: "recurring_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_recurring_transactions_expense_categories_ExpenseCategoryId",
                table: "recurring_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_recurring_transactions_income_categories_IncomeCategoryId",
                table: "recurring_transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_accounts_AccountId",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_accounts_DestinationAccountId",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_expense_categories_ExpenseCategoryId",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_income_categories_IncomeCategoryId",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_investments_InvestmentId",
                table: "transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_transactions_recurring_transactions_RecurringTransactionId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_transactions_AccountId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_transactions_DestinationAccountId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_transactions_ExpenseCategoryId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_transactions_IncomeCategoryId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_transactions_RecurringTransactionId",
                table: "transactions");

            migrationBuilder.DropIndex(
                name: "IX_recurring_transactions_AccountId",
                table: "recurring_transactions");

            migrationBuilder.DropIndex(
                name: "IX_recurring_transactions_ExpenseCategoryId",
                table: "recurring_transactions");

            migrationBuilder.DropIndex(
                name: "IX_recurring_transactions_IncomeCategoryId",
                table: "recurring_transactions");

            migrationBuilder.DropIndex(
                name: "IX_recurring_transaction_runs_GeneratedTransactionId",
                table: "recurring_transaction_runs");

            migrationBuilder.DropIndex(
                name: "IX_investments_AccountId",
                table: "investments");

            migrationBuilder.DropIndex(
                name: "IX_investment_snapshots_InvestmentId",
                table: "investment_snapshots");

            migrationBuilder.DropIndex(
                name: "IX_balance_snapshots_AccountId",
                table: "balance_snapshots");
        }
    }
}
