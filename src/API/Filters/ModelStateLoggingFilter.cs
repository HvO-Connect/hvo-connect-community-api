using System.IO;
using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Logging;

namespace API.Filters;

public class ModelStateLoggingFilter : IAsyncActionFilter
{
    private readonly ILogger<ModelStateLoggingFilter> _logger;

    public ModelStateLoggingFilter(ILogger<ModelStateLoggingFilter> logger)
    {
        _logger = logger;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (context.ModelState.IsValid)
        {
            await next();
            return;
        }

        var method = context.HttpContext.Request.Method;
        var path = context.HttpContext.Request.Path;

        // Error messages can contain entered values, so only the field names are logged.
        var fields = context.ModelState
            .Where(kv => kv.Value?.Errors.Count > 0)
            .Select(kv => kv.Key)
            .ToList();
        _logger.LogWarning("Invalid request for {Method} {Path}. Fields: {Fields}", method, path, string.Join(", ", fields));

        if (SensitiveLogging.Enabled)
        {
            var errors = context.ModelState
                .SelectMany(kv => kv.Value!.Errors.Select(e => $"{kv.Key}: {e.ErrorMessage}"));
            _logger.LogDebug("Validation errors for {Method} {Path}: {Errors}", method, path, string.Join("; ", errors));
        }

        var details = new ValidationProblemDetails(context.ModelState)
        {
            Title = "One or more validation errors occurred.",
            Status = StatusCodes.Status400BadRequest
        };

        context.Result = new BadRequestObjectResult(details);
    }
}
