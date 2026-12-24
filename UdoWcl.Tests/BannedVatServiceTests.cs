using Microsoft.EntityFrameworkCore;
using UdoWcl.ApiService.DTOs;
using UdoWcl.ApiService.Services;
using UdoWcl.Models.Data;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class BannedVatServiceTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task CreateAsync_RejectsStoreFromAnotherCompany()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db, "C1");
        var other = await AddCompanyAsync(db, "C2");
        var foreignStore = await AddStoreAsync(db, other.Id, "Other");

        var service = new BannedVatService(db);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CreateAsync(company.Id, new CreateBannedVatRequest("090041666", foreignStore.Id, null), "op"));

        Assert.Equal("StoreNotInCompany", ex.Message);
        Assert.Empty(db.BannedVats);
    }

    [Fact]
    public async Task CreateAsync_StoresBanAgainstTheSelectedStore()
    {
        await using var db = CreateContext();
        var company = await AddCompanyAsync(db, "C1");
        var store = await AddStoreAsync(db, company.Id, "Athens");

        var service = new BannedVatService(db);
        var dto = await service.CreateAsync(
            company.Id, new CreateBannedVatRequest("090041666", store.Id, "fleet"), "op");

        Assert.Equal(store.Id, dto.StoreId);
        Assert.Equal("Athens", dto.StoreName);
        Assert.Equal("090041666", dto.VatNumber);

        var listed = await service.GetByCompanyAsync(company.Id);
        var row = Assert.Single(listed);
        Assert.Equal(store.Id, row.StoreId);
        Assert.Equal("Athens", row.StoreName);
    }

    private static async Task<Company> AddCompanyAsync(AppDbContext db, string name)
    {
        var company = new Company { Name = name, VatNumber = name, Email = name + "@x", Phone = "p" };
        db.Companies.Add(company);
        await db.SaveChangesAsync();
        return company;
    }

    private static async Task<Store> AddStoreAsync(AppDbContext db, int companyId, string name)
    {
        var store = new Store
        {
            CompanyId = companyId,
            BusinessName = name,
            VatNumber = "123456789",
            ZipCode = "10000",
            Address = "Addr",
            City = "Athens",
            Region = "Attica",
            Phone = "2100000000",
            Email = "s@x.test"
        };
        db.Stores.Add(store);
        await db.SaveChangesAsync();
        return store;
    }
}
