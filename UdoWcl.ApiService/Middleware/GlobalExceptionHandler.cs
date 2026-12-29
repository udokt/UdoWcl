using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using UdoWcl.ApiService.Common;

namespace UdoWcl.ApiService.Middleware
{
    // Emits the same ApiResponse<T> envelope ({ success, data, errorMessage }) used by all
    // controllers, so both UdoWcl.Web and UdoWcl.MobileApp can parse/localize errorMessage codes
    // consistently regardless of whether the exception was caught by a controller or fell
    // through to this global handler.
    internal static class GlobalExceptionHandler
    {
        public static async Task HandleAsync(HttpContext context)
        {
            var feature = context.Features.Get<IExceptionHandlerFeature>();
            var ex = feature?.Error;
            var loggerFactory = context.RequestServices.GetService(typeof(ILoggerFactory)) as ILoggerFactory;
            var logger = loggerFactory?.CreateLogger("UdoWcl.ApiService.Middleware.GlobalExceptionHandler");

            if (ex == null)
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return;
            }

            int status;
            string errorCode;

            switch (ex)
            {
                case DbUpdateConcurrencyException:
                    status = StatusCodes.Status409Conflict;
                    errorCode = "ConcurrencyConflict";
                    logger?.LogWarning(ex, "Concurrency conflict: {Message}", ex.Message);
                    break;
                case DbUpdateException:
                    status = StatusCodes.Status409Conflict;
                    errorCode = "UpdateFailed";
                    logger?.LogError(ex, "Database update error");
                    break;
                case KeyNotFoundException:
                    status = StatusCodes.Status404NotFound;
                    errorCode = "NotFound";
                    logger?.LogWarning(ex, "Record not found: {Message}", ex.Message);
                    break;
                case InvalidOperationException ioe:
                    status = StatusCodes.Status400BadRequest;
                    errorCode = ioe.Message ?? "Invalid operation";
                    logger?.LogInformation(ex, "Invalid operation: {Message}", errorCode);
                    break;
                default:
                    status = StatusCodes.Status500InternalServerError;
                    errorCode = "UnexpectedError";
                    logger?.LogError(ex, "Unhandled exception");
                    break;
            }

            var envelope = ApiResponse<object>.Fail(errorCode);
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            await context.Response.WriteAsync(JsonSerializer.Serialize(envelope, opts));
        }
    }
}

