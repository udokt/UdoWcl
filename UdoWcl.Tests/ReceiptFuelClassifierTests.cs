using UdoWcl.ApiService.EngineNo9;
using UdoWcl.ApiService.Services;

namespace UdoWcl.Tests;

public class ReceiptFuelClassifierTests
{
    private static readonly string[] Registry = ["DIESEL", " UNLEADED 95 "];

    private static ScanResult Scan(string provider, params ScanLine[] lines) => new()
    {
        Provider = provider,
        IsProviderSupported = true,
        FuelCode = lines.FirstOrDefault()?.Description,
        Litres = lines.Sum(l => l.Quantity),
        Lines = lines
    };

    [Theory]
    [InlineData("s1ecos")]
    [InlineData("epsilonnet")]
    [InlineData("eskap")]
    public void ShopItemFirst_FuelIsStillFound_AndShopQuantityIsNotLitres(string provider)
    {
        var fuel = ReceiptFuelClassifier.Classify(
            Scan(provider, new ScanLine("COFFEE", 2), new ScanLine("DIESEL", 30)), Registry);

        Assert.Equal(new ReceiptFuel("DIESEL", 30), fuel);
    }

    [Fact]
    public void SameFuelOnSeveralLines_IsSummed()
    {
        var fuel = ReceiptFuelClassifier.Classify(
            Scan("epsilonnet", new ScanLine("DIESEL", 10), new ScanLine("COFFEE", 1), new ScanLine("DIESEL", 5.5)), Registry);

        Assert.Equal(new ReceiptFuel("DIESEL", 15.5), fuel);
    }

    [Fact]
    public void NoFuelLine_HasZeroLitres_AndKeepsFirstDescription()
    {
        var fuel = ReceiptFuelClassifier.Classify(
            Scan("s1ecos", new ScanLine("COFFEE", 2), new ScanLine("CAR SHAMPOO", 40)), Registry);

        Assert.Equal(new ReceiptFuel("COFFEE", 0), fuel);
    }

    [Theory]
    [InlineData("s1ecos", null)]
    [InlineData("epsilonnet", null)]
    [InlineData("parochos", null)]
    [InlineData("eskap", "MixedFuelCodes")]
    public void TwoFuels_CountOnlyTheFirst_AndOnlyEskapRejects(string provider, string? expectedReject)
    {
        var fuel = ReceiptFuelClassifier.Classify(
            Scan(provider, new ScanLine("DIESEL", 30), new ScanLine("UNLEADED 95", 20)), Registry);

        Assert.Equal(new ReceiptFuel("DIESEL", 30, expectedReject), fuel);
    }

    [Theory]
    [InlineData("s1ecos", null)]
    [InlineData("eskap", "MixedFuelCodes")]
    public void NoRegistry_KeepsParserValues_AndEskapStillRejectsMixedDescriptions(string provider, string? expectedReject)
    {
        var fuel = ReceiptFuelClassifier.Classify(
            Scan(provider, new ScanLine("DIESEL", 30), new ScanLine("COFFEE", 2)), []);

        Assert.Equal(new ReceiptFuel("DIESEL", 32, expectedReject), fuel);
    }

    [Fact]
    public void NoLines_KeepsParserValues()
    {
        var scan = new ScanResult { Provider = "aade", IsProviderSupported = true, FuelCode = "DIESEL", Litres = 12.3 };

        Assert.Equal(new ReceiptFuel("DIESEL", 12.3), ReceiptFuelClassifier.Classify(scan, Registry));
    }
}
