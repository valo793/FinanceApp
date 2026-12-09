using System.Net;

namespace FinanceApp.Desktop.Exceptions;

public sealed class ApiProblemException(HttpStatusCode statusCode, string message) : Exception(message)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}

