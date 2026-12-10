using System.Net;
using FinanceApp.Desktop.Services;
using FluentAssertions;
using Xunit;

namespace FinanceApp.UnitTests;

public class SessionRestorePolicyTests
{
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.BadRequest)]
    public void Forgets_session_when_server_rejects_refresh(HttpStatusCode status) =>
        SessionRestorePolicy.ShouldForgetSession(status).Should().BeTrue();

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public void Keeps_session_on_server_or_transient_errors(HttpStatusCode status) =>
        SessionRestorePolicy.ShouldForgetSession(status).Should().BeFalse();

    [Fact]
    public void Keeps_session_when_no_response_arrived() =>
        SessionRestorePolicy.ShouldForgetSession(null).Should().BeFalse();
}
