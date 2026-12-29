using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;

namespace UdoWcl.ApiService.Infrastructure;

/// <summary>
/// Global tenant guard: on every route that contains <c>{companyId}</c>, the caller's token must
/// belong to that company (PlatformAdmin may access any). It runs for all controllers, so a new
/// endpoint is protected without writing its own check. It only covers the company in the route;
/// record ids and ids in the request body must still be looked up within that company.
/// </summary>
public sealed class CompanyAccessFilter : IAuthorizationFilter
{
    public const string RouteKey = "companyId";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        if (!context.RouteData.Values.TryGetValue(RouteKey, out var routeValue))
            return;

        // Deliberately public endpoints (member registration, public company info).
        if (context.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            return;

        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedObjectResult(ApiResponse<object>.Fail("Unauthorized"));
            return;
        }

        if (int.TryParse(routeValue?.ToString(), out var companyId)
            && StaffUserHelpers.CanAccessCompany(user, companyId))
            return;

        context.Result = new ObjectResult(ApiResponse<object>.Fail("Forbidden"))
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }
}
