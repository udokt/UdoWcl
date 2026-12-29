using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class S1ProviderTests
{
    private static readonly Uri QrUri = new("https://einvoice.s1ecos.gr/p/demo");

    /// <summary>Synthetic page with the structure of the S1 tax view: one table per invoice line.</summary>
    private static string Page(
        string docType = "1.1",
        string vat = "999000001",
        string mark = "400000000000001",
        string date = "28/12/2026",
        string total = "71,50",
        params (string Description, string Quantity)[] lines) => $"""
        <html><body>
        <div class="sparkle-tab-panel  "><table class="InvoiceLineTable"><tr><td>Ποσότητα</td><td>999,00</td></tr></table></div>
        <div class="sparkle-tab-panel no-print ">
          <div class="InvoiceHeader"><table class="table InvoiceLineTable">
            <tr><td>Ημερομηνία Έκδοσης</td><td>{date}</td></tr>
            <tr><td>Είδος Παραστατικού</td><td>{docType}</td></tr>
          </table></div>
          <table class="table Party"><tr><td><h3>Στοιχεία Εκδότη</h3></td></tr><tr><td>ΑΦΜ</td><td>{vat}</td></tr></table>
          <table class="table InvoiceSummary"><tr><td>Συνολική Αξία</td><td>{total}</td></tr></table>
          <table><tr><td>Μοναδικός Αριθμός Καταχώρησης Παραστατικού</td><td>{mark}</td></tr></table>
          {string.Concat(lines.Select((l, i) => $"""
            <div class="InvoiceLines"><table class="table InvoiceLineTable">
              <tr><td>ΑΑ Γραμμής</td><td>{i + 1}</td></tr>
              <tr><td>Περιγραφή Είδους</td><td>{l.Description}</td></tr>
              <tr><td>Ποσότητα</td><td>{l.Quantity}</td></tr>
              <tr><td>Είδος Ποσότητας</td><td>1</td></tr>
              <tr><td>Καθαρή Αξία</td><td>1.000,50</td></tr>
              <tr><td>Ποσό ΦΠΑ</td><td>240,12</td></tr>
            </table></div>
            """))}
        </div></body></html>
        """;

    [Fact]
    public void Parse_PairsEachLinesDescriptionWithItsQuantity()
    {
        var result = ProviderS1.Parse(Page(lines: [("CAR SHAMPOO", "2,0000"), ("DIESEL", "1.030,5000")]), QrUri);

        Assert.Null(result.RejectReason);
        Assert.Equal(
            [
                new ScanLine("CAR SHAMPOO", 2) { Unit = "1", NetAmount = 1000.50m, VatAmount = 240.12m, GrossAmount = 1240.62m },
                new ScanLine("DIESEL", 1030.5) { Unit = "1", NetAmount = 1000.50m, VatAmount = 240.12m, GrossAmount = 1240.62m }
            ],
            result.Lines);
        Assert.Equal("SOFTONE_999000001", result.SerialNumber);
        Assert.Equal("400000000000001", result.TransactionId);
        Assert.Equal(71.50m, result.TotalValue);
        // Values used when the company has no fuel registry: first line's name, all quantities.
        Assert.Equal("CAR SHAMPOO", result.FuelCode);
        Assert.Equal(1032.5, result.Litres, 3);
    }

    [Fact]
    public void Parse_KeepsOnlyTheVisiblePartOfADoubleEncodedDescription()
    {
        var result = ProviderS1.Parse(Page(lines: [("DIESEL 0,002%&amp;lt;s&amp;lt;=0,1%s max", "30,00")]), QrUri);

        Assert.Equal("DIESEL 0,002%", result.FuelCode);
        Assert.Equal("DIESEL 0,002%", Assert.Single(result.Lines).Description);
    }

    [Theory]
    [InlineData("1.1", null)]
    [InlineData("1.6", null)]
    [InlineData("2.1", null)] // service invoice
    [InlineData("2.4", null)]
    [InlineData("11.1", null)]
    [InlineData("11.2", null)]
    [InlineData("11.3", null)]
    [InlineData("11.5", null)]
    [InlineData("11.4", "InvalidDocumentType")] // retail credit note
    [InlineData("5.1", "InvalidDocumentType")]
    [InlineData("5.2", "InvalidDocumentType")]
    [InlineData("9.3", "InvalidDocumentType")] // delivery note
    [InlineData("", "InvalidDocumentType")]
    public void Parse_AcceptsSalesAndRetailReceipts_ButNotCreditNotes(string docType, string? expected)
    {
        var result = ProviderS1.Parse(Page(docType: docType, lines: [("DIESEL", "30,00")]), QrUri);

        Assert.Equal(expected, result.RejectReason);
    }

    [Theory]
    [InlineData("", "400000000000001", "28/12/2026", "71,50", "QrParseError")]
    [InlineData("999000001", "", "28/12/2026", "71,50", "QrParseError")]
    [InlineData("999000001", "400000000000001", "", "71,50", "QrParseError")]
    [InlineData("999000001", "400000000000001", "28/12/2026", "0,00", "NonPositiveAmount")]
    [InlineData("999000001", "400000000000001", "28/12/2026", "-5,00", "NonPositiveAmount")]
    public void Parse_RejectsMissingMandatoryData(string vat, string mark, string date, string total, string expected)
    {
        var result = ProviderS1.Parse(
            Page(vat: vat, mark: mark, date: date, total: total, lines: [("DIESEL", "30,00")]), QrUri);

        Assert.Equal(expected, result.RejectReason);
    }

    [Fact]
    public void Parse_UnreadableLines_DoNotRejectTheReceipt()
    {
        var result = ProviderS1.Parse(Page(), QrUri);

        Assert.Null(result.RejectReason);
        Assert.Empty(result.Lines);
        Assert.Equal(71.50m, result.TotalValue);
    }
}
