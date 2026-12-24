using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests;

public class ContentInteractionsControllerTests
{
    /// <summary>Captures the arguments the controller passes down, without touching a real DbContext.</summary>
    private class RecordingContentInteractionService : IContentInteractionService
    {
        public int? LastCompanyId { get; private set; }
        public int? LastMemberId { get; private set; }
        public IReadOnlyList<RecordInteractionRequest>? LastInteractions { get; private set; }
        public int CallCount { get; private set; }
        public int ReturnValue { get; set; }

        public Task<int> RecordBatchAsync(int companyId, int memberId,
            IReadOnlyList<RecordInteractionRequest> interactions, CancellationToken ct = default)
        {
            CallCount++;
            LastCompanyId = companyId;
            LastMemberId = memberId;
            LastInteractions = interactions;
            return Task.FromResult(ReturnValue);
        }
    }

    private static ContentInteractionsController CreateController(
        RecordingContentInteractionService service, ClaimsPrincipal user)
    {
        var controller = new ContentInteractionsController(service)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            }
        };
        return controller;
    }

    private static ClaimsPrincipal MemberPrincipal(int companyId, int memberId)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "Member"),
            new Claim("companyId", companyId.ToString()),
            new Claim("memberId", memberId.ToString())
        ], "TestAuth");
        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task RecordBatch_Forbids_WhenNoMemberIdClaim()
    {
        var service = new RecordingContentInteractionService();
        // Authenticated, but with no "memberId" claim at all (e.g. a non-member token).
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, "Operator"), new Claim("companyId", "1")], "TestAuth"));
        var controller = CreateController(service, user);

        var result = await controller.RecordBatch(1, new RecordInteractionBatchRequest([]));

        Assert.IsType<ForbidResult>(result.Result);
        Assert.Equal(0, service.CallCount);
    }

    [Fact]
    public async Task RecordBatch_Forbids_WhenCompanyClaimDoesNotMatchRouteCompany()
    {
        var service = new RecordingContentInteractionService();
        // Member of company 1 trying to post against company 2's route.
        var user = MemberPrincipal(companyId: 1, memberId: 42);
        var controller = CreateController(service, user);

        var result = await controller.RecordBatch(2, new RecordInteractionBatchRequest([]));

        Assert.IsType<ForbidResult>(result.Result);
        Assert.Equal(0, service.CallCount);
    }

    [Fact]
    public async Task RecordBatch_UsesMemberIdFromJwt_NeverFromBody()
    {
        var service = new RecordingContentInteractionService { ReturnValue = 2 };
        var user = MemberPrincipal(companyId: 1, memberId: 42);
        var controller = CreateController(service, user);

        var request = new RecordInteractionBatchRequest(
        [
            new RecordInteractionRequest("Promotion", 10, "Impression"),
            new RecordInteractionRequest("SpecialOffer", 20, "Click")
        ]);

        var result = await controller.RecordBatch(1, request);

        Assert.Equal(1, service.CallCount);
        Assert.Equal(1, service.LastCompanyId);
        Assert.Equal(42, service.LastMemberId); // from the JWT claim, not any field on the request body
        Assert.Equal(2, service.LastInteractions!.Count);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<object>>(ok.Value);
        Assert.True(body.Success);
    }

    [Fact]
    public async Task RecordBatch_PlatformAdmin_CanPostToAnyCompany_EvenWithoutCompanyClaim()
    {
        var service = new RecordingContentInteractionService { ReturnValue = 1 };
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Role, "PlatformAdmin"),
            new Claim("memberId", "7")
        ], "TestAuth");
        var controller = CreateController(service, new ClaimsPrincipal(identity));

        var result = await controller.RecordBatch(999,
            new RecordInteractionBatchRequest([new RecordInteractionRequest("Promotion", 1, "Impression")]));

        Assert.IsType<OkObjectResult>(result.Result);
        Assert.Equal(999, service.LastCompanyId);
    }
}
