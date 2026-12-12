using HiveSpace.BuildingBlocks.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json.Serialization;

namespace HiveSpace.BuildingBlocks.Errors;

/// <summary>
/// A field-level problem inside an <see cref="ApiError"/>. <paramref name="Args"/> fills <c>{name}</c> placeholders in the
/// localized message (FEAT-012 D-7); it is never serialized.
/// </summary>
public sealed record FieldError(
    string Field,
    string Code,
    string? Message = null,
    [property: JsonIgnore] IReadOnlyDictionary<string, long>? Args = null);

/// <summary>The error envelope every REST rejection uses: <c>{ code, message, details[] }</c> (dev-standards §5, FR-LOC-004).</summary>
public sealed record ApiError(
    string Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<FieldError>? Details = null);

/// <summary>Picks the response language from <c>Accept-Language</c>: <c>vi</c> (default) or <c>en</c> (D-2).</summary>
public static class LanguageResolver
{
    public static string Resolve(string? acceptLanguage)
    {
        if (string.IsNullOrWhiteSpace(acceptLanguage))
        {
            return MessageCatalog.DefaultLanguage;
        }

        foreach (var part in acceptLanguage.Split(',', StringSplitOptions.TrimEntries))
        {
            var tag = part.Split(';')[0].Trim();
            var primary = tag.Split('-')[0].ToLowerInvariant();
            if (primary is "vi" or "en")
            {
                return primary;
            }
        }

        return MessageCatalog.DefaultLanguage;
    }
}

/// <summary>Writes the error envelope: expected failures get their registered status and a localized message; anything else is a 500.</summary>
public static partial class ApiErrorResponder
{
    public static async Task WriteAsync(HttpContext context, Exception? exception)
    {
        var language = LanguageResolver.Resolve(context.Request.Headers.AcceptLanguage.ToString());

        if (exception is ApiException api)
        {
            var details = api.Details?
                .Select(d => d with { Message = d.Message ?? MessageCatalog.Format(d.Code, language, d.Args) })
                .ToList();
            context.Response.StatusCode = MessageCatalog.StatusOf(api.Code);
            if (api.RetryAfterSeconds is { } retryAfter)
            {
                context.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }

            await context.Response.WriteAsJsonAsync(
                new ApiError(api.Code, MessageCatalog.MessageOf(api.Code, language), details));
            return;
        }

        if (exception is not null)
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ApiErrors");
            LogUnhandled(logger, exception);
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(
            new ApiError(ErrorCodes.Internal, MessageCatalog.MessageOf(ErrorCodes.Internal, language)));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}

public static class ErrorHandlingExtensions
{
    /// <summary>Turns <see cref="ApiException"/> into a localized 4xx envelope and unhandled exceptions into a 500 envelope.</summary>
    public static WebApplication UseApiErrors(this WebApplication app)
    {
        app.UseExceptionHandler(handler => handler.Run(context =>
            ApiErrorResponder.WriteAsync(context, context.Features.Get<IExceptionHandlerFeature>()?.Error)));

        return app;
    }

    /// <summary>Registers <see cref="ApiAuthorizationResultHandler"/>, so 401 and 403 from authorization use the error envelope too.</summary>
    public static IServiceCollection AddApiErrors(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ApiAuthorizationResultHandler>();
        return services;
    }
}
