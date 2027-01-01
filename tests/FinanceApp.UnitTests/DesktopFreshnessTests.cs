using System.Net;
using System.Net.Http.Json;
using System.Runtime.Versioning;
using FinanceApp.Contracts.Auth;
using FinanceApp.Desktop.Controls;
using FinanceApp.Desktop.Services;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

/// <summary>A tab that was already seen opens without asking the server again, unless something may have changed.</summary>
[SupportedOSPlatform("windows")]
public sealed class DesktopFreshnessTests
{
    [Fact]
    public async Task Reading_keeps_what_is_on_screen_good()
    {
        var api = Api(HttpStatusCode.OK);
        var asked = api.Now;

        await api.GetInvestmentsAsync();

        api.IsFresh(asked).Should().BeTrue();
        api.IsFresh(null).Should().BeFalse("nothing was asked for yet");
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.InternalServerError)] // the server may have saved before it failed
    public async Task Any_write_makes_every_screen_ask_again(HttpStatusCode answer)
    {
        var api = Api(answer);
        var asked = api.Now;

        try { await api.DeleteInvestmentAsync(Guid.NewGuid()); } catch (Exception) when (answer != HttpStatusCode.NoContent) { }

        api.IsFresh(asked).Should().BeFalse();
        api.IsFresh(api.Now).Should().BeTrue();
    }

    [Fact]
    public async Task What_one_person_saw_is_not_good_for_the_next()
    {
        var api = Api(HttpStatusCode.OK);
        var asked = api.Now;

        await api.LoginAsync(new LoginRequest { Email = "bruno@example.com", Password = "x" });

        api.IsFresh(asked).Should().BeFalse();
    }

    [Fact]
    public void An_answer_older_than_a_minute_is_asked_again()
    {
        var api = Api(HttpStatusCode.OK);

        api.IsFresh(api.Now with { At = Environment.TickCount64 - 61_000 }).Should().BeFalse();
    }

    [Theory]
    [InlineData(2.66f)]
    [InlineData(0f)]
    public void The_star_fills_the_middle_and_leaves_the_corners_empty(float yaw)
    {
        const int rows = 24, columns = rows * 2;
        var star = StarDrawing.Draw(rows, yaw, time: 9);

        star.Should().HaveCount(rows * columns);
        star[rows / 2 * columns + columns / 2].Glyph.Should().NotBe(' ');
        foreach (var corner in new[] { 0, columns - 1, (rows - 1) * columns, rows * columns - 1 }) star[corner].Glyph.Should().Be(' ');
        star.Should().OnlyContain(x => x.Pink >= 0 && x.Pink <= 1 && x.Strength >= 0 && x.Strength <= 1);
    }

    private static ApiClient Api(HttpStatusCode status) =>
        new(new Uri("http://127.0.0.1:5999/"), new Fixed(status),
            new SessionStorage(Path.Combine(Path.GetTempPath(), "financeapp-freshness-" + Guid.NewGuid().ToString("N"))));

    private sealed class Fixed(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = request.RequestUri!.AbsolutePath.EndsWith("login") ? JsonContent.Create(new { accessToken = "a", refreshToken = "r", expiresIn = 60, user = new { id = Guid.NewGuid(), fullName = "Bruno", theme = "dark", email = "bruno@example.com" } }) : JsonContent.Create(Array.Empty<int>())
            });
    }
}
