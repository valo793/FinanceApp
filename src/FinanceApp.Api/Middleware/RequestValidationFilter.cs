using FinanceApp.Application.Validation;
using FinanceApp.Contracts.Accounts;
using FinanceApp.Contracts.Auth;
using FinanceApp.Contracts.Categories;
using FinanceApp.Contracts.Investments;
using FinanceApp.Contracts.Recurring;
using FinanceApp.Contracts.Transactions;
using FluentValidation;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FinanceApp.Api.Middleware;

/// <summary>
/// Runs the validator of every request body before the action, so no write reaches a service unchecked.
/// A request without its own validator uses the one of its base type (UpdateAccountRequest, UpdateRecurringRequest).
/// </summary>
public sealed class RequestValidationFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null || ValidatorFor(context.HttpContext.RequestServices, argument.GetType()) is not { } validator)
                continue;

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            if (!result.IsValid)
                throw new ValidationException(result.Errors);
        }

        await next();
    }

    private static IValidator? ValidatorFor(IServiceProvider services, Type type)
    {
        for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            if (services.GetService(typeof(IValidator<>).MakeGenericType(current)) is IValidator validator)
                return validator;
        }
        return null;
    }
}

public static class RequestValidation
{
    public static IServiceCollection AddRequestValidators(this IServiceCollection services) => services
        .AddScoped<IValidator<LoginRequest>, LoginRequestValidator>()
        .AddScoped<IValidator<CreateAccountRequest>, CreateAccountRequestValidator>()
        .AddScoped<IValidator<UpsertTransactionRequest>, UpsertTransactionRequestValidator>()
        .AddScoped<IValidator<CreateInvestmentRequest>, CreateInvestmentRequestValidator>()
        .AddScoped<IValidator<UpdateInvestmentRequest>, UpdateInvestmentRequestValidator>()
        .AddScoped<IValidator<CreateRecurringRequest>, CreateRecurringRequestValidator>()
        .AddScoped<IValidator<CreateCategoryRequest>, CreateCategoryRequestValidator>()
        .AddScoped<IValidator<UpdateCategoryRequest>, UpdateCategoryRequestValidator>();
}
