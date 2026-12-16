using FinanceApp.Api.Middleware;
using FinanceApp.Application.Validation;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Domain.Entities;
using FinanceApp.Infrastructure.Persistence;
using FinanceApp.Infrastructure.Services;
using FluentAssertions;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>FI00 findings FIN-05, FIN-06, FIN-21, SEC-08, SEC-09 and SEC-12.</summary>
public sealed class InputValidationTests
{
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    // ---- transactions -------------------------------------------------------------------------

    [Fact]
    public void A_regular_expense_is_valid() =>
        Errors(Entry()).Should().BeEmpty();

    [Theory]
    [InlineData("banana")]
    [InlineData("")]
    public void An_unknown_transaction_type_is_refused(string type) =>
        Errors(Entry(type: type)).Should().Contain(x => x.PropertyName == nameof(UpsertTransactionRequest.TransactionType));

    [Fact]
    public void A_negative_or_zero_amount_is_refused()
    {
        Errors(Entry(amount: -50m)).Should().NotBeEmpty();
        Errors(Entry(amount: 0m)).Should().NotBeEmpty();
    }

    [Fact]
    public void An_adjustment_may_be_negative_but_not_zero()
    {
        Errors(Entry(type: "adjustment", amount: -10m)).Should().BeEmpty();
        Errors(Entry(type: "adjustment", amount: 0m)).Should().NotBeEmpty();
    }

    [Fact]
    public void An_unknown_status_is_refused() =>
        Errors(Entry(status: "paid")).Should().Contain(x => x.PropertyName == nameof(UpsertTransactionRequest.Status));

    [Fact]
    public void An_entry_needs_an_account() =>
        Errors(Entry(noAccount: true)).Should().Contain(x => x.PropertyName == nameof(UpsertTransactionRequest.AccountId));

    [Fact]
    public void A_transfer_needs_two_different_accounts()
    {
        Errors(Entry(type: "transfer", destination: Other)).Should().BeEmpty();
        Errors(Entry(type: "transfer", destination: Account)).Should().NotBeEmpty();
        Errors(Entry(type: "transfer", destination: null)).Should().NotBeEmpty();
    }

    [Fact]
    public void A_purchase_needs_an_asset_a_quantity_and_a_price()
    {
        Errors(Entry(type: "investment_buy", investment: Guid.NewGuid(), quantity: 10m, price: 5m)).Should().BeEmpty();
        Errors(Entry(type: "investment_buy", investment: null, quantity: 10m, price: 5m)).Should().NotBeEmpty();
        Errors(Entry(type: "investment_buy", investment: Guid.NewGuid(), quantity: -10m, price: 5m)).Should().NotBeEmpty();
        Errors(Entry(type: "investment_sell", investment: Guid.NewGuid(), quantity: 10m, price: 0m)).Should().NotBeEmpty();
    }

    // ---- investments, recurrences, categories ---------------------------------------------------

    [Fact]
    public void An_investment_cannot_have_a_negative_quantity_or_price()
    {
        var validator = new CreateInvestmentRequestValidator();
        validator.Validate(new CreateInvestmentRequest { Name = "Ação", Quantity = 10, AveragePrice = 5, CurrentPrice = 6 }).IsValid.Should().BeTrue();
        validator.Validate(new CreateInvestmentRequest { Name = "Ação", Quantity = -1, AveragePrice = 5, CurrentPrice = 6 }).IsValid.Should().BeFalse();
        validator.Validate(new CreateInvestmentRequest { Name = "Ação", Quantity = 1, AveragePrice = -5, CurrentPrice = 6 }).IsValid.Should().BeFalse();
        validator.Validate(new CreateInvestmentRequest { Name = " ", Quantity = 1, AveragePrice = 5, CurrentPrice = 6 }).IsValid.Should().BeFalse();
        new UpdateInvestmentRequestValidator()
            .Validate(new UpdateInvestmentRequest { Name = "Ação", Quantity = -1, LockVersion = 1 }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void A_recurrence_needs_a_positive_amount_a_known_frequency_and_a_coherent_period()
    {
        var validator = new CreateRecurringRequestValidator();
        validator.Validate(Recurrence()).IsValid.Should().BeTrue();
        validator.Validate(Recurrence(frequency: "daily")).IsValid.Should().BeTrue("the desktop offers it");
        validator.Validate(Recurrence(amount: 0)).IsValid.Should().BeFalse();
        validator.Validate(Recurrence(frequency: "hourly")).IsValid.Should().BeFalse();
        validator.Validate(Recurrence(interval: 0)).IsValid.Should().BeFalse();
        validator.Validate(Recurrence(kind: "transfer")).IsValid.Should().BeFalse();
        validator.Validate(Recurrence(end: new DateOnly(2026, 11, 1))).IsValid.Should().BeFalse();
    }

    [Fact]
    public void A_category_cannot_have_a_negative_budget()
    {
        new CreateCategoryRequestValidator().Validate(new CreateCategoryRequest { Name = "Casa", MonthlyBudgetLimit = -1 }).IsValid.Should().BeFalse();
        new CreateCategoryRequestValidator().Validate(new CreateCategoryRequest { Name = "Casa", MonthlyBudgetLimit = 500 }).IsValid.Should().BeTrue();
        new UpdateCategoryRequestValidator().Validate(new UpdateCategoryRequest { Name = "", LockVersion = 1 }).IsValid.Should().BeFalse();
    }

    // ---- the filter runs them on every request ---------------------------------------------------

    [Fact]
    public async Task Every_request_body_is_validated_before_the_action_runs()
    {
        var context = ActionContext(new { request = (object)Entry(type: "banana") });
        var ran = false;

        var action = () => new RequestValidationFilter().OnActionExecutionAsync(context, () => { ran = true; return Task.FromResult<ActionExecutedContext>(null!); });

        await action.Should().ThrowAsync<ValidationException>();
        ran.Should().BeFalse();
    }

    [Fact]
    public async Task A_derived_request_uses_the_validator_of_its_base()
    {
        var update = new UpdateRecurringRequest
        {
            AccountId = Account, TransactionKind = "expense", Description = "Aluguel",
            StartDate = new DateOnly(2026, 12, 1), DefaultAmount = -1, LockVersion = 1
        };

        var action = () => new RequestValidationFilter().OnActionExecutionAsync(ActionContext(new { request = (object)update }), () => Task.FromResult<ActionExecutedContext>(null!));

        await action.Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task A_valid_request_reaches_the_action()
    {
        var ran = false;
        await new RequestValidationFilter().OnActionExecutionAsync(
            ActionContext(new { id = (object)Guid.NewGuid(), request = (object)Entry() }),
            () => { ran = true; return Task.FromResult<ActionExecutedContext>(null!); });
        ran.Should().BeTrue();
    }

    // ---- references must exist for the same user -------------------------------------------------

    [Fact]
    public async Task An_entry_on_an_account_that_does_not_exist_is_refused()
    {
        await using var db = Db();
        var action = () => Transactions(db).CreateAsync(Guid.NewGuid(), Entry(account: Guid.NewGuid()), default);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        db.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task An_operation_on_an_asset_that_does_not_exist_is_refused()
    {
        await using var db = Db();
        var user = Guid.NewGuid();
        var account = new Account(user, "Conta", "checking", "BRL", 0, true, true);
        db.Add(account);
        await db.SaveChangesAsync();

        var action = () => Transactions(db).CreateAsync(user,
            Entry(type: "investment_buy", account: account.Id, investment: Guid.NewGuid(), quantity: 1, price: 10), default);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        db.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task A_transfer_between_currencies_is_refused()
    {
        await using var db = Db();
        var user = Guid.NewGuid();
        var reais = new Account(user, "Conta", "checking", "BRL", 0, true, true);
        var dollars = new Account(user, "Conta USD", "checking", "USD", 0, true, true);
        db.AddRange(reais, dollars);
        await db.SaveChangesAsync();

        var action = () => Transactions(db).CreateAsync(user, Entry(type: "transfer", account: reais.Id, destination: dollars.Id), default);

        await action.Should().ThrowAsync<ValidationException>();
        db.Transactions.Should().BeEmpty();
    }

    [Fact]
    public async Task An_investment_in_a_wallet_that_does_not_exist_is_refused()
    {
        await using var db = Db();
        var (service, _) = PositionIntegrityTests.CreateServices(db);
        var user = Guid.NewGuid();

        var missing = () => service.CreateAsync(user, new CreateInvestmentRequest { WalletId = Guid.NewGuid(), Name = "Ação" }, default);
        await missing.Should().ThrowAsync<KeyNotFoundException>();

        // The desktop sends no wallet at all; that keeps working.
        var created = await service.CreateAsync(user, new CreateInvestmentRequest { Name = "Ação" }, default);
        created.Name.Should().Be("Ação");
    }

    [Fact]
    public async Task A_recurrence_on_an_account_that_does_not_exist_is_refused()
    {
        await using var db = Db();
        var action = () => new RecurringService(db).CreateAsync(Guid.NewGuid(), Recurrence(account: Guid.NewGuid()), default);

        await action.Should().ThrowAsync<KeyNotFoundException>();
        db.RecurringTransactions.Should().BeEmpty();
    }

    // ---- errors keep their meaning -------------------------------------------------------------

    [Fact]
    public async Task A_broken_business_rule_is_a_bad_request_not_a_server_error()
    {
        var rule = Record.Exception(() => new Transaction(Guid.NewGuid(), "transfer", "x", "confirmed", default, 1, null, "BRL", Account, Account));

        (await StatusFor(rule!)).Should().Be(400);
    }

    [Fact]
    public async Task A_concurrent_change_is_a_conflict() =>
        (await StatusFor(new DbUpdateConcurrencyException("changed"))).Should().Be(409);

    [Fact]
    public async Task Other_failures_are_still_server_errors() =>
        (await StatusFor(new InvalidOperationException("configuration missing"))).Should().Be(500);

    // ---- helpers ---------------------------------------------------------------------------------

    private static UpsertTransactionRequest Entry(
        string type = "expense", decimal amount = 100m, string status = "confirmed", Guid? account = null, Guid? destination = null,
        Guid? investment = null, decimal? quantity = null, decimal? price = null, bool noAccount = false) => new()
    {
        TransactionType = type,
        Description = "teste",
        Status = status,
        CompetenceDate = new DateOnly(2026, 12, 1),
        AmountActual = amount,
        AccountId = noAccount ? null : account ?? Account,
        DestinationAccountId = destination,
        InvestmentId = investment,
        InvestmentQuantity = quantity,
        UnitPrice = price
    };

    private static IReadOnlyList<FluentValidation.Results.ValidationFailure> Errors(UpsertTransactionRequest request) =>
        new UpsertTransactionRequestValidator().Validate(request).Errors;

    private static CreateRecurringRequest Recurrence(
        decimal amount = 100, string frequency = "monthly", int interval = 1, string kind = "expense", DateOnly? end = null, Guid? account = null) => new()
    {
        AccountId = account ?? Account,
        TransactionKind = kind,
        Description = "Aluguel",
        Frequency = frequency,
        IntervalValue = interval,
        StartDate = new DateOnly(2026, 12, 1),
        EndDate = end,
        DefaultAmount = amount
    };

    private static ActionExecutingContext ActionContext(object arguments)
    {
        var services = new ServiceCollection();
        services.AddRequestValidators();
        var http = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var values = arguments.GetType().GetProperties().ToDictionary(x => x.Name, x => x.GetValue(arguments));
        return new ActionExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()), [], values!, new object());
    }

    private static async Task<int> StatusFor(Exception exception)
    {
        var http = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        await new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance).TryHandleAsync(http, exception, default);
        return http.Response.StatusCode;
    }

    private static TransactionService Transactions(FinanceDbContext db) => new(db, new CustodyService(db, new SystemClock()));

    private static FinanceDbContext Db() =>
        new(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase($"input-validation-{Guid.NewGuid()}").Options);
}
