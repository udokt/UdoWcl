using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.ApiService.Services;

public class StoreService(AppDbContext db) : IStoreService
{
    public async Task<IEnumerable<StoreDto>> GetByCompanyAsync(int companyId) =>
        await db.Stores
            .Where(s => s.CompanyId == companyId)
            .Include(s => s.StoreStoreGroups)
                .ThenInclude(sg => sg.StoreGroup)
            .Select(s => ToDto(s))
            .ToListAsync();

    public async Task<StoreDto?> GetByIdAsync(int companyId, int id)
    {
        var s = await db.Stores
            .Include(s => s.StoreStoreGroups)
                .ThenInclude(sg => sg.StoreGroup)
            .FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId);
        return s is null ? null : ToDto(s);
    }

    public async Task<StoreDto> CreateAsync(int companyId, CreateStoreRequest req)
    {
        var store = new Store
        {
            CompanyId     = companyId,
            BusinessName  = req.BusinessName,
            VatNumber     = req.VatNumber,
            ZipCode       = req.ZipCode,
            Address       = req.Address,
            City          = req.City,
            Region        = req.Region,
            Phone         = req.Phone,
            Email         = req.Email,
            Description   = req.Description,
            OwnerFirstName = req.OwnerFirstName,
            OwnerLastName  = req.OwnerLastName,
            Latitude      = req.Latitude,
            Longitude     = req.Longitude
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        return ToDto(store);
    }

    public async Task UpdateAsync(int companyId, int id, CreateStoreRequest req)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Store {id} not found");
        store.BusinessName   = req.BusinessName;
        store.VatNumber      = req.VatNumber;
        store.ZipCode        = req.ZipCode;
        store.Address        = req.Address;
        store.City           = req.City;
        store.Region         = req.Region;
        store.Phone          = req.Phone;
        store.Email          = req.Email;
        store.Description    = req.Description;
        store.OwnerFirstName = req.OwnerFirstName;
        store.OwnerLastName  = req.OwnerLastName;
        store.Latitude       = req.Latitude;
        store.Longitude      = req.Longitude;
        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int companyId, int id)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Store {id} not found");
        db.Stores.Remove(store);
        await db.SaveChangesAsync();
    }

    public async Task<IEnumerable<TaxMachineDto>> GetTaxMachinesAsync(int companyId, int storeId) =>
        await db.TaxMachines
            .Where(t => t.StoreId == storeId && t.Store.CompanyId == companyId)
            .Include(t => t.Store)
            .Select(t => new TaxMachineDto(t.SerialNumber, t.StoreId, t.Store.BusinessName, t.IsActive))
            .ToListAsync();

    public async Task<TaxMachineDto> AddTaxMachineAsync(int companyId, int storeId, CreateTaxMachineRequest req)
    {
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == storeId && s.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Store {storeId} not found");
        var tm = new TaxMachine { SerialNumber = req.SerialNumber, StoreId = storeId };
        db.TaxMachines.Add(tm);
        await db.SaveChangesAsync();
        return new TaxMachineDto(tm.SerialNumber, storeId, store.BusinessName, tm.IsActive);
    }

    public async Task RemoveTaxMachineAsync(int companyId, string serialNumber)
    {
        var tm = await db.TaxMachines
            .FirstOrDefaultAsync(t => t.SerialNumber == serialNumber && t.Store.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Tax machine {serialNumber} not found");
        db.TaxMachines.Remove(tm);
        await db.SaveChangesAsync();
    }

    public async Task<StoreStatsDto> GetStatsAsync(int companyId, int storeId)
    {
        if (!await db.Stores.AnyAsync(s => s.Id == storeId && s.CompanyId == companyId))
            throw new KeyNotFoundException($"Store {storeId} not found");

        var serials = await db.TaxMachines
            .Where(t => t.StoreId == storeId)
            .Select(t => t.SerialNumber)
            .ToListAsync();

        var membersRegistered = await db.Members
            .CountAsync(m => m.RegStoreId == storeId);

        var totalTransactions = await db.Receipts
            .CountAsync(r => serials.Contains(r.TaxMachineSerial));

        var totalPointsAwarded = await db.Receipts
            .Where(r => serials.Contains(r.TaxMachineSerial))
            .SumAsync(r => (int?)r.PointsAwarded) ?? 0;

        var rewardsRedeemed = await db.Redemptions
            .CountAsync(r => r.RedeemedAtStoreId == storeId);

        return new StoreStatsDto(storeId, membersRegistered, totalTransactions, totalPointsAwarded, rewardsRedeemed, serials.Count);
    }

    private static StoreDto ToDto(Store s) => new(
        s.Id, s.BusinessName, s.VatNumber, s.ZipCode,
        s.Address, s.City, s.Region, s.Phone, s.Email,
        s.Description, s.OwnerFirstName, s.OwnerLastName,
        s.Latitude, s.Longitude, s.IsActive,
        s.StoreStoreGroups?.Select(sg => new StoreGroupDto(
            sg.StoreGroup.Id,
            sg.StoreGroup.CompanyId,
            sg.StoreGroup.Name,
            sg.StoreGroup.Description,
            sg.StoreGroup.IsActive,
            0 // Will not populate StoreCount in this context
        )).ToList()
    );

    // ── Store Groups ────────────────────────────────────────────────────────────────────────

    public async Task<IEnumerable<StoreGroupDto>> GetGroupsAsync(int companyId) =>
        await db.StoreGroups
            .Where(g => g.CompanyId == companyId)
            .Select(g => new StoreGroupDto(
                g.Id,
                g.CompanyId,
                g.Name,
                g.Description,
                g.IsActive,
                g.StoreStoreGroups.Count
            ))
            .ToListAsync();

    public async Task<StoreGroupDto?> GetGroupByIdAsync(int companyId, int groupId)
    {
        var group = await db.StoreGroups
            .Include(g => g.StoreStoreGroups)
            .FirstOrDefaultAsync(g => g.Id == groupId && g.CompanyId == companyId);
        if (group is null) return null;
        return new StoreGroupDto(
            group.Id,
            group.CompanyId,
            group.Name,
            group.Description,
            group.IsActive,
            group.StoreStoreGroups.Count
        );
    }

    public async Task<StoreGroupDto> CreateGroupAsync(int companyId, CreateStoreGroupRequest req)
    {
        var group = new StoreGroup
        {
            CompanyId = companyId,
            Name = req.Name,
            Description = req.Description
        };
        db.StoreGroups.Add(group);
        await db.SaveChangesAsync();
        return new StoreGroupDto(group.Id, group.CompanyId, group.Name, group.Description, group.IsActive, 0);
    }

    public async Task UpdateGroupAsync(int companyId, int groupId, UpdateStoreGroupRequest req)
    {
        var group = await db.StoreGroups
            .FirstOrDefaultAsync(g => g.Id == groupId && g.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Group {groupId} not found");
        group.Name = req.Name;
        group.Description = req.Description;
        group.IsActive = req.IsActive;
        await db.SaveChangesAsync();
    }

    public async Task DeleteGroupAsync(int companyId, int groupId)
    {
        var group = await db.StoreGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Group {groupId} not found");
        db.StoreGroups.Remove(group);
        await db.SaveChangesAsync();
    }

    public async Task AddStoreToGroupAsync(int storeId, int groupId, int companyId)
    {
        // Validate store belongs to company
        var store = await db.Stores.FirstOrDefaultAsync(s => s.Id == storeId && s.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Store {storeId} not found in company {companyId}");

        // Validate group belongs to company
        var group = await db.StoreGroups.FirstOrDefaultAsync(g => g.Id == groupId && g.CompanyId == companyId)
            ?? throw new KeyNotFoundException($"Group {groupId} not found in company {companyId}");

        // Check if already exists
        var exists = await db.StoreStoreGroups.AnyAsync(sg => sg.StoreId == storeId && sg.StoreGroupId == groupId);
        if (exists) return; // Already in group, no-op

        var storeGroup = new StoreStoreGroup
        {
            StoreId = storeId,
            StoreGroupId = groupId
        };
        db.StoreStoreGroups.Add(storeGroup);
        await db.SaveChangesAsync();
    }

    public async Task RemoveStoreFromGroupAsync(int storeId, int groupId, int companyId)
    {
        var storeGroup = await db.StoreStoreGroups
            .FirstOrDefaultAsync(sg => sg.StoreId == storeId && sg.StoreGroupId == groupId
                && sg.StoreGroup.CompanyId == companyId);
        if (storeGroup is null) return; // Not in group, no-op

        db.StoreStoreGroups.Remove(storeGroup);
        await db.SaveChangesAsync();
    }
}
