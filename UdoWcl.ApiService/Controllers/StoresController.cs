using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;

namespace UdoWcl.ApiService.Controllers;

[ApiController]
[Route("api/companies/{companyId:int}/[controller]")]
[Authorize(Roles = "PlatformAdmin,Operator,CashierPos,Member")]
public class StoresController(IStoreService storeService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IEnumerable<StoreDto>>>> GetAll(int companyId)
    {
        var result = await storeService.GetByCompanyAsync(companyId);
        return Ok(ApiResponse<IEnumerable<StoreDto>>.Ok(result));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ApiResponse<StoreDto>>> GetById(int companyId, int id)
    {
        var store = await storeService.GetByIdAsync(companyId, id);
        if (store is null) return NotFound(ApiResponse<StoreDto>.Fail("StoreNotFound"));
        return Ok(ApiResponse<StoreDto>.Ok(store));
    }

    [HttpPost]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<StoreDto>>> Create(int companyId, CreateStoreRequest request)
    {
        var store = await storeService.CreateAsync(companyId, request);
        return CreatedAtAction(nameof(GetById), new { companyId, id = store.Id },
            ApiResponse<StoreDto>.Ok(store));
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> Update(int companyId, int id, CreateStoreRequest request)
    {
        await storeService.UpdateAsync(companyId, id, request);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(int companyId, int id)
    {
        await storeService.DeleteAsync(companyId, id);
        return Ok(ApiResponse.OkEmpty());
    }

    // ── Tax Machines ──────────────────────────────────────────────────────────

    [HttpGet("{storeId:int}/stats")]
    public async Task<ActionResult<ApiResponse<StoreStatsDto>>> GetStats(int companyId, int storeId)
    {
        var stats = await storeService.GetStatsAsync(companyId, storeId);
        return Ok(ApiResponse<StoreStatsDto>.Ok(stats));
    }

    [HttpGet("{storeId:int}/taxmachines")]
    public async Task<ActionResult<ApiResponse<IEnumerable<TaxMachineDto>>>> GetTaxMachines(int companyId, int storeId)
    {
        var result = await storeService.GetTaxMachinesAsync(companyId, storeId);
        return Ok(ApiResponse<IEnumerable<TaxMachineDto>>.Ok(result));
    }

    [HttpPost("{storeId:int}/taxmachines")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<TaxMachineDto>>> AddTaxMachine(
        int companyId, int storeId, CreateTaxMachineRequest request)
    {
        var tm = await storeService.AddTaxMachineAsync(companyId, storeId, request);
        return Ok(ApiResponse<TaxMachineDto>.Ok(tm));
    }

    [HttpDelete("taxmachines/{serialNumber}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> RemoveTaxMachine(int companyId, string serialNumber)
    {
        await storeService.RemoveTaxMachineAsync(companyId, serialNumber);
        return Ok(ApiResponse.OkEmpty());
    }

    // ── Store Groups ────────────────────────────────────────────────────────────────────────

    [HttpGet("groups")]
    public async Task<ActionResult<ApiResponse<IEnumerable<StoreGroupDto>>>> GetGroups(int companyId)
    {
        var groups = await storeService.GetGroupsAsync(companyId);
        return Ok(ApiResponse<IEnumerable<StoreGroupDto>>.Ok(groups));
    }

    [HttpGet("groups/{groupId:int}")]
    public async Task<ActionResult<ApiResponse<StoreGroupDto>>> GetGroup(int companyId, int groupId)
    {
        var group = await storeService.GetGroupByIdAsync(companyId, groupId);
        if (group is null) return NotFound(ApiResponse<StoreGroupDto>.Fail("GroupNotFound"));
        return Ok(ApiResponse<StoreGroupDto>.Ok(group));
    }

    [HttpPost("groups")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<StoreGroupDto>>> CreateGroup(
        int companyId, CreateStoreGroupRequest request)
    {
        var group = await storeService.CreateGroupAsync(companyId, request);
        return Ok(ApiResponse<StoreGroupDto>.Ok(group));
    }

    [HttpPut("groups/{groupId:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> UpdateGroup(
        int companyId, int groupId, UpdateStoreGroupRequest request)
    {
        await storeService.UpdateGroupAsync(companyId, groupId, request);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpDelete("groups/{groupId:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> DeleteGroup(int companyId, int groupId)
    {
        await storeService.DeleteGroupAsync(companyId, groupId);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpPost("{storeId:int}/groups/{groupId:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> AddStoreToGroup(
        int companyId, int storeId, int groupId)
    {
        await storeService.AddStoreToGroupAsync(storeId, groupId, companyId);
        return Ok(ApiResponse.OkEmpty());
    }

    [HttpDelete("{storeId:int}/groups/{groupId:int}")]
    [Authorize(Roles = "PlatformAdmin,Operator")]
    public async Task<ActionResult<ApiResponse<object>>> RemoveStoreFromGroup(
        int companyId, int storeId, int groupId)
    {
        await storeService.RemoveStoreFromGroupAsync(storeId, groupId, companyId);
        return Ok(ApiResponse.OkEmpty());
    }
}
