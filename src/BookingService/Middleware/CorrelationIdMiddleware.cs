namespace BookingService.Middleware;

/// <summary>
/// Middleware, извлекающий сквозной идентификатор корреляции из заголовка
/// X-Correlation-Id или генерирующий новый. Помещает идентификатор в
/// HttpContext.Items и в заголовок ответа, а также открывает log scope,
/// чтобы корреляция автоматически попадала во все журнальные записи.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ContextKey = "CorrelationId";

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }

        context.Items[ContextKey] = correlationId;
        context.Response.Headers[HeaderName] = correlationId;

        using (_logger.BeginScope(new Dictionary<string, object>
        {
            ["correlationId"] = correlationId,
            ["path"] = context.Request.Path.ToString()
        }))
        {
            await _next(context);
        }
    }
}

public static class HttpContextCorrelationExtensions
{
    public static string GetCorrelationId(this HttpContext context)
    {
        if (context.Items.TryGetValue(CorrelationIdMiddleware.ContextKey, out var value) && value is string s && !string.IsNullOrEmpty(s))
        {
            return s;
        }

        var fresh = Guid.NewGuid().ToString("N");
        context.Items[CorrelationIdMiddleware.ContextKey] = fresh;
        return fresh;
    }
}
