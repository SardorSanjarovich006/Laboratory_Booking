namespace LaboratoryBooking.Middleware;

public sealed class CsrfProtectionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        var requiresHeader = !HttpMethods.IsGet(method)
            && !HttpMethods.IsHead(method)
            && !HttpMethods.IsOptions(method);

        if (requiresHeader
            && (!context.Request.Headers.TryGetValue("X-Requested-With", out var requestedWith)
                || !string.Equals(requestedWith.ToString(), "XMLHttpRequest", StringComparison.Ordinal)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                message = "Holatni o‘zgartiruvchi so‘rovlar X-Requested-With: XMLHttpRequest sarlavhasini talab qiladi."
            });
            return;
        }

        await next(context);
    }
}
