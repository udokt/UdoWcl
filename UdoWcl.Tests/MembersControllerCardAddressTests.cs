using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests;

public class MembersControllerCardAddressTests
{
    private static readonly UpdateMemberCardAddressRequest Request = new("CARD", "Street", "City", "12345");

    [Fact]
    public void UpdateCardAddress_IsRestrictedToPlatformAdminAndOperator()
    {
        var method = typeof(MembersController).GetMethod(nameof(MembersController.UpdateCardAddress));
        Assert.NotNull(method);

        var roles = method!.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Select(a => a.Roles)
            .Single();

        Assert.Equal("PlatformAdmin,Operator", roles);
    }

    [Fact]
    public async Task UpdateCardAddress_OperatorOfAnotherCompany_IsForbidden_AndServiceNotCalled()
    {
        var stub = StubMemberService.Create(out var service);
        var controller = CreateController(service, "Operator", companyClaim: "2");

        var result = await controller.UpdateCardAddress(1, 10, Request);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task UpdateCardAddress_OperatorWithoutCompanyClaim_IsForbidden()
    {
        var stub = StubMemberService.Create(out var service);
        var controller = CreateController(service, "Operator", companyClaim: null);

        var result = await controller.UpdateCardAddress(1, 10, Request);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task UpdateCardAddress_OperatorOfSameCompany_Succeeds()
    {
        var stub = StubMemberService.Create(out var service);
        var controller = CreateController(service, "Operator", companyClaim: "1");

        var result = await controller.UpdateCardAddress(1, 10, Request);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task UpdateCardAddress_PlatformAdmin_CanEditAnyCompany()
    {
        var stub = StubMemberService.Create(out var service);
        var controller = CreateController(service, "PlatformAdmin", companyClaim: null);

        var result = await controller.UpdateCardAddress(7, 10, Request);

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task UpdateCardAddress_UnknownMember_ReturnsNotFound()
    {
        var stub = StubMemberService.Create(out var service);
        stub.Throw = new KeyNotFoundException();
        var controller = CreateController(service, "PlatformAdmin", companyClaim: null);

        var result = await controller.UpdateCardAddress(1, 10, Request);

        Assert.IsType<NotFoundObjectResult>(result.Result);
    }

    private static MembersController CreateController(IMemberService service, string role, string? companyClaim)
    {
        var claims = new List<Claim> { new(ClaimTypes.Role, role) };
        if (companyClaim is not null) claims.Add(new Claim("companyId", companyClaim));
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));

        return new MembersController(service, null!, null!, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            }
        };
    }

    // Only UpdateCardAddressAsync is exercised; any other call on the stub is a test bug.
    public class StubMemberService : DispatchProxy
    {
        public int Calls { get; private set; }
        public Exception? Throw { get; set; }

        public static StubMemberService Create(out IMemberService service)
        {
            service = Create<IMemberService, StubMemberService>();
            return (StubMemberService)(object)service;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IMemberService.UpdateCardAddressAsync))
                throw new NotSupportedException(targetMethod?.Name);
            Calls++;
            return Throw is null ? Task.CompletedTask : Task.FromException(Throw);
        }
    }
}
