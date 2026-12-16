using System.Net;
using System.Runtime.Versioning;
using System.Text;
using FinanceApp.Contracts.Transactions;
using FinanceApp.Desktop.Exceptions;
using FinanceApp.Desktop.Services;
using FinanceApp.Desktop.ViewModels;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>The desktop reports what really happened (FI00 finding SIM-10), against a fake API.</summary>
[SupportedOSPlatform("windows")]
public sealed class DesktopFeedbackTests
{
    [Fact]
    public async Task A_refused_entry_is_reported_as_a_failure_with_the_servers_reason()
    {
        var api = Api((HttpMethod.Post, "api/v1/transactions", Problem(HttpStatusCode.BadRequest, "O valor deve ser maior que zero.")));
        var viewModel = new TransactionsViewModel(api);

        var created = await viewModel.CreateTransactionAsync(new UpsertTransactionRequest
        {
            TransactionType = "expense", Description = "x", Status = "confirmed", CompetenceDate = new DateOnly(2026, 12, 1), AmountActual = 0
        });

        created.Should().BeFalse();
        viewModel.ErrorMessage.Should().Be("O valor deve ser maior que zero.");
    }

    [Fact]
    public async Task A_delete_that_fails_is_not_reported_as_done()
    {
        var id = Guid.NewGuid();
        var viewModel = new TransactionsViewModel(Api((HttpMethod.Delete, $"api/v1/transactions/{id}", Status(HttpStatusCode.InternalServerError))));

        (await viewModel.DeleteTransactionAsync(id)).Should().BeFalse();
        viewModel.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_write_that_worked_is_reported_as_done_even_if_the_list_does_not_reload()
    {
        var id = Guid.NewGuid();
        var viewModel = new TransactionsViewModel(Api((HttpMethod.Delete, $"api/v1/transactions/{id}", Status(HttpStatusCode.NoContent))));

        (await viewModel.DeleteTransactionAsync(id)).Should().BeTrue();
    }

    [Fact]
    public async Task A_conflict_on_create_is_not_called_a_change_by_another_user()
    {
        var api = Api((HttpMethod.Post, "api/v1/categories/expense", Problem(HttpStatusCode.Conflict, "Já existe uma categoria com esse nome.")));

        var create = () => api.CreateExpenseCategoryAsync(new FinanceApp.Contracts.Categories.CreateCategoryRequest { Name = "Casa" });

        (await create.Should().ThrowAsync<ApiProblemException>()).Which.Message.Should().Be("Já existe uma categoria com esse nome.");
    }

    [Fact]
    public async Task A_conflict_on_edit_is_a_concurrent_change()
    {
        var id = Guid.NewGuid();
        var api = Api((HttpMethod.Put, $"api/v1/investments/{id}/pin", Status(HttpStatusCode.Conflict)));

        await api.Invoking(x => x.TogglePinInvestmentAsync(id)).Should().ThrowAsync<ConcurrencyConflictException>();
    }

    [Fact]
    public async Task An_unknown_ticker_and_an_unavailable_check_are_told_apart()
    {
        var unknown = Api((HttpMethod.Get, "api/v1/investments/validate?ticker=XXXX", Status(HttpStatusCode.NotFound)));
        (await unknown.ValidateTickerAsync("XXXX")).Should().BeNull();

        var down = Api((HttpMethod.Get, "api/v1/investments/validate?ticker=PETR4", Status(HttpStatusCode.TooManyRequests)));
        await down.Invoking(x => x.ValidateTickerAsync("PETR4")).Should().ThrowAsync<ApiProblemException>();
    }

    // ---- fake API --------------------------------------------------------------------------------

    private static ApiClient Api(params (HttpMethod Method, string Path, Func<HttpResponseMessage> Answer)[] routes) =>
        new(new Uri("http://127.0.0.1:5999/"), new FakeApi(routes),
            new SessionStorage(Path.Combine(Path.GetTempPath(), "financeapp-feedback-" + Guid.NewGuid().ToString("N"))));

    private static Func<HttpResponseMessage> Status(HttpStatusCode status) => () => new HttpResponseMessage(status);

    private static Func<HttpResponseMessage> Problem(HttpStatusCode status, string title) => () => new HttpResponseMessage(status)
    {
        Content = new StringContent($$"""{"title":"{{title}}","status":{{(int)status}}}""", Encoding.UTF8, "application/problem+json")
    };

    /// <summary>Answers the listed routes; any other request (such as the reload after a write) fails with 503.</summary>
    private sealed class FakeApi((HttpMethod Method, string Path, Func<HttpResponseMessage> Answer)[] routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery.TrimStart('/');
            var route = routes.FirstOrDefault(r => r.Method == request.Method && r.Path == path);
            return Task.FromResult(route.Answer?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
