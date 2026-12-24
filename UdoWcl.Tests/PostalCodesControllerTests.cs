using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UdoWcl.ApiService.Common;
using UdoWcl.ApiService.Controllers;
using UdoWcl.ApiService.DTOs;
using UdoWcl.Models.Data;
using UdoWcl.Models.ElPostcodes;
using UdoWcl.Models.Entities;

namespace UdoWcl.Tests;

public class PostalCodesControllerTests
{
    [Fact]
    public async Task GetByCode_GreekHit_IgnoresElPostcodes()
    {
        await using var app = CreateApp();
        await using var el = CreateEl();
        app.GreekPostalCodes.Add(new GreekPostalCode
        {
            Code = "15125",
            City = "Μαρούσι",
            Municipality = "Αμαρουσίου",
            RegionalUnit = "Βόρειος Τομέας Αθηνών",
            Region = "Αττική"
        });
        el.Postcodes.Add(new ElPostcode { Code = "15125", Place = "ΑΛΛΟ" });
        await app.SaveChangesAsync(TestContext.Current.CancellationToken);
        await el.SaveChangesAsync(TestContext.Current.CancellationToken);

        var ok = await OkBody(app, el, "15125");

        Assert.Equal("Μαρούσι", ok.Data!.City);
        Assert.Equal("Αμαρουσίου", ok.Data.Municipality);
        Assert.Equal("Βόρειος Τομέας Αθηνών", ok.Data.RegionalUnit);
        Assert.Equal("Αττική", ok.Data.Region);
    }

    [Fact]
    public async Task GetByCode_ElPlace_ReturnsTrimmedCityAndSpaces()
    {
        await using var app = CreateApp();
        await using var el = CreateEl();
        el.Postcodes.Add(new ElPostcode { Code = "15351", Place = "  ΠΑΛΛΗΝΗ  ", NotFound = true });
        await el.SaveChangesAsync(TestContext.Current.CancellationToken);

        var ok = await OkBody(app, el, "15351");

        Assert.Equal("ΠΑΛΛΗΝΗ", ok.Data!.City);
        Assert.Equal(" ", ok.Data.Municipality);
        Assert.Equal(" ", ok.Data.RegionalUnit);
        Assert.Equal(" ", ok.Data.Region);
    }

    [Fact]
    public async Task GetByCode_BlankElPlace_EchoesCode()
    {
        await using var app = CreateApp();
        await using var el = CreateEl();
        el.Postcodes.Add(new ElPostcode { Code = "52058", Place = "   ", NotFound = true });
        await el.SaveChangesAsync(TestContext.Current.CancellationToken);

        var ok = await OkBody(app, el, "52058");

        Assert.Equal("52058", ok.Data!.City);
        Assert.Equal(string.Empty, ok.Data.Municipality);
        Assert.Equal(string.Empty, ok.Data.RegionalUnit);
        Assert.Equal(string.Empty, ok.Data.Region);
    }

    [Fact]
    public async Task GetByCode_UnknownCode_EchoesCode()
    {
        await using var app = CreateApp();
        await using var el = CreateEl();

        var ok = await OkBody(app, el, "99999");

        Assert.Equal("99999", ok.Data!.City);
        Assert.Equal(string.Empty, ok.Data.Municipality);
    }

    [Fact]
    public async Task GetByCode_InvalidCode_IsBadRequest()
    {
        await using var app = CreateApp();
        await using var el = CreateEl();
        var controller = CreateController(app, el);

        var result = await controller.GetByCode("1512");

        var bad = Assert.IsType<BadRequestObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<PostalCodeDto>>(bad.Value);
        Assert.False(body.Success);
        Assert.Equal("InvalidPostalCode", body.ErrorMessage);
    }

    private static async Task<ApiResponse<PostalCodeDto>> OkBody(AppDbContext app, ElPostcodesDbContext el, string code)
    {
        var result = await CreateController(app, el).GetByCode(code);
        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<ApiResponse<PostalCodeDto>>(ok.Value);
        Assert.True(body.Success);
        return body;
    }

    private static PostalCodesController CreateController(AppDbContext app, ElPostcodesDbContext el) =>
        new(app, el, NullLogger<PostalCodesController>.Instance);

    private static AppDbContext CreateApp()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static ElPostcodesDbContext CreateEl()
    {
        var options = new DbContextOptionsBuilder<ElPostcodesDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new ElPostcodesDbContext(options);
    }
}
