using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class EskapProviderTests
{
    private static readonly Uri QrUri = new("https://www.eskap.gr/invoice/demo0000000000000000000000000001");

    // ESKAP invoice HTML trimmed to the structure the parser reads; identifiers are made up.
    private static string Invoice(
        string issuerVat = "999000003",
        string buyerVat = "999000004",
        bool includeCounterparty = true,
        string mark = "400000000000001",
        string issueDate = "05/10/2026",
        string total = "300,00€",
        string docType = "Τιμολόγιο Πώλησης",
        params (string Code, string Desc, string Qty)[] lines)
    {
        if (lines.Length == 0)
            lines = new[] { ("0001", "ΠΕΤΡΕΛΑΙΟ TITAN", "142.32") };

        var lineRows = string.Concat(lines.Select(l => $"""
            <tr>
                <td>{l.Code}</td>
                <td>{l.Desc}<br /></td>
                <td>ΤΕΜΑΧΙΑ</td>
                <td>{l.Qty}</td>
                <td>1.70€</td>
                <td>241,94€</td>
                <td>24.00%</td>
                <td>58,07€</td>
                <td>300,01€</td>
                <td>0</td>
            </tr>
            """));

        var counterparty = includeCounterparty ? $"""
            <div class="col-lg-12 col-md-12 border rounded p-4">
              <div>
                <div><span class="fw-semibold mb-3 text-gray">Στοιχεία Συναλλασσόμενου</span><hr class="box"></div>
                <div class="table-responsive">
                  <table class="table w-auto border-0 m-0"><tbody>
                    <tr><td class="fw-normal border-0">Επωνυμία:</td><td class="text-gray fw-light border-0">DEMO BUYER</td></tr>
                    <tr><td class="fw-normal border-0">Α.Φ.Μ.:</td><td class="text-gray fw-light border-0">{buyerVat}</td></tr>
                  </tbody></table>
                </div>
              </div>
            </div>
            """ : string.Empty;

        return $$"""
            <!DOCTYPE html>
            <html><head><title>ESKAP</title></head><body>
            <div class="box box-2-4 p-3">
              <div class="col-lg-12 col-md-12 border rounded p-4">
                <div>
                  <div><span class="fw-semibold mb-3 text-gray">Στοιχεία Εκδότη</span><hr class="box"></div>
                  <div>
                    <ul class="list-unstyled">
                      <li class="fw-semibold">DEMO STATION</li>
                      <li><span class="fw-normal">Α.Φ.Μ.: </span><span class="fw-light">{{issuerVat}}</span></li>
                      <li><span class="fw-normal">Δ.Ο.Υ.: </span><span class="fw-light">DEMO</span></li>
                    </ul>
                  </div>
                </div>
              </div>
              <div class="col-lg-12 col-md-12 border p-4 rounded">
                <div>
                  <div><span class="fw-semibold mb-3 text-gray">Στοιχεία Παραστατικού</span><hr class="box"></div>
                  <div class="invoice-wrapper">
                    <ul class="list-unstyled labels">
                      <li class="fw-normal">Είδος Παραστατικού:</li>
                      <li class="fw-normal">Ημερομηνία Διαβίβασης:</li>
                      <li class="fw-normal">Ημερομηνία Έκδοσης:</li>
                      <li class="fw-normal">Σειρά Παραστατικού:</li>
                      <li class="fw-normal">Α/Α Παραστατικού:</li>
                    </ul>
                    <ul class="list-unstyled values">
                      <li class="text-gray fw-light">{{docType}}</li>
                      <li class="text-gray fw-light">05/10/2026 10:28:31</li>
                      <li class="text-gray fw-light">{{issueDate}}</li>
                      <li class="text-gray fw-light">1ΤΔΑΠ</li>
                      <li class="text-gray fw-light">003658</li>
                    </ul>
                  </div>
                </div>
              </div>
              {{counterparty}}
            </div>
            <div class="col-lg-12 px-3">
              <div class="col-lg-12 col-md-12 border rounded p-4 table-responsive">
                <table id="materialTable" class="table table-striped">
                  <thead class="table-dark text-white"><tr>
                    <th>Κωδικός</th><th>Περιγραφή</th><th>Μ.Μ.</th><th>Ποσότητα</th>
                    <th>Τιμή Μονάδος</th><th>Καθαρή Αξία</th><th>% Φ.Π.Α.</th>
                    <th>Αξία Φ.Π.Α.</th><th>Συνολική Αξία</th><th>Αξία Έκπτωσης</th>
                  </tr></thead>
                  <tbody>{{lineRows}}</tbody>
                </table>
              </div>
            </div>
            <div class="box box-3 p-3">
              <div class="col-lg-12 col-md-12 border p-4 rounded">
                <div>
                  <div><span class="fw-semibold mb-3 text-gray">Σύνολα Παραστατικού</span><hr class="line"></div>
                  <div class="d-flex w-100 gap-5">
                    <ul class="list-unstyled">
                      <li class="fw-normal">Καθαρή Αξία:</li>
                      <li class="fw-normal">Αξία Φ.Π.Α.:</li>
                      <li class="fw-normal">Συνολική Αξία:</li>
                      <li class="fw-normal">Πληρωτέο:</li>
                    </ul>
                    <ul class="list-unstyled">
                      <li class="text-gray fw-light">241,94€</li>
                      <li class="text-gray fw-light">58,06€</li>
                      <li class="text-gray fw-light">{{total}}</li>
                      <li class="text-gray fw-light">0,00€</li>
                    </ul>
                  </div>
                </div>
              </div>
              <div class="col-lg-12 col-md-12 border rounded p-4">
                <div>
                  <div><span class="fw-semibold mb-3 text-gray">Σήμανση</span><hr class="line"></div>
                  <ul class="list-unstyled">
                    <li class="fw-semibold">Αναγνωριστικό Παραστατικού</li>
                    <li class="fw-light text-break">0000000000000000000000000000000000000001</li>
                    <li class="fw-semibold">Μοναδικός Αριθμός Καταχώρησης Παραστατικού</li>
                    <li class="fw-light">{{mark}}</li>
                  </ul>
                </div>
              </div>
            </div>
            </body></html>
            """;
    }

    [Fact]
    public void Parse_RealInvoice_ExtractsAllFields()
    {
        var result = ProviderEskap.Parse(Invoice(), QrUri);

        Assert.True(result.IsProviderSupported);
        Assert.Null(result.RejectReason);
        Assert.Equal("eskap", result.Provider);
        Assert.Equal("ESKAP_999000003", result.SerialNumber);
        Assert.Equal("999000003", result.VatNumber);
        Assert.Equal("999000004", result.MemberVatNumber);
        Assert.Equal("400000000000001", result.TransactionId);
        Assert.Equal(300.00m, result.TotalValue);
        Assert.Equal(142.32, result.Litres, 2);
        Assert.Equal("ΠΕΤΡΕΛΑΙΟ TITAN", result.FuelCode);
        // 05/10/2026 00:00 Athens (EEST, UTC+3) → 04/10/2026 21:00 UTC
        Assert.Equal(new DateTime(2026, 10, 4, 21, 0, 0, DateTimeKind.Utc), result.ReceiptDateTime);
    }

    [Fact]
    public void Parse_RetailReceiptWithoutCounterparty_HasNullMemberVat()
    {
        var result = ProviderEskap.Parse(Invoice(includeCounterparty: false), QrUri);

        Assert.True(result.IsProviderSupported);
        Assert.Null(result.RejectReason);
        Assert.Null(result.MemberVatNumber);
    }

    [Fact]
    public void Parse_MultipleLinesSameFuel_SumsLitres()
    {
        var result = ProviderEskap.Parse(
            Invoice(lines: new[]
            {
                ("0001", "ΠΕΤΡΕΛΑΙΟ TITAN", "100.00"),
                ("0001", "ΠΕΤΡΕΛΑΙΟ TITAN", "42.32")
            }),
            QrUri);

        Assert.Null(result.RejectReason);
        Assert.Equal(142.32, result.Litres, 2);
        Assert.Equal("ΠΕΤΡΕΛΑΙΟ TITAN", result.FuelCode);
    }

    [Fact]
    public void Parse_MultipleLinesDifferentProducts_ReturnsLinesForTheClassifierToJudge()
    {
        var result = ProviderEskap.Parse(
            Invoice(lines: new[]
            {
                ("0001", "ΠΕΤΡΕΛΑΙΟ TITAN", "100.00"),
                ("0002", "UNLEADED 95", "42.32")
            }),
            QrUri);

        Assert.Null(result.RejectReason);
        Assert.Equal(
            [
                new ScanLine("ΠΕΤΡΕΛΑΙΟ TITAN", 100)
                    { Unit = "ΤΕΜΑΧΙΑ", NetAmount = 241.94m, VatPercent = 24m, VatAmount = 58.07m, GrossAmount = 300.01m },
                new ScanLine("UNLEADED 95", 42.32)
                    { Unit = "ΤΕΜΑΧΙΑ", NetAmount = 241.94m, VatPercent = 24m, VatAmount = 58.07m, GrossAmount = 300.01m }
            ],
            result.Lines);
    }

    [Theory]
    [InlineData("Πιστωτικό Τιμολόγιο / Συσχετιζόμενο")]
    [InlineData("ΠΙΣΤΩΤΙΚΟ ΣΤΟΙΧΕΙΟ ΛΙΑΝΙΚΗΣ")]
    public void Parse_CreditNote_IsRejected(string docType)
    {
        var result = ProviderEskap.Parse(Invoice(docType: docType), QrUri);

        Assert.Equal("InvalidDocumentType", result.RejectReason);
    }

    [Fact]
    public void Parse_ZeroTotal_RejectsNonPositive()
    {
        var result = ProviderEskap.Parse(Invoice(total: "0,00€"), QrUri);

        Assert.True(result.IsProviderSupported);
        Assert.Equal("NonPositiveAmount", result.RejectReason);
    }

    [Fact]
    public void Parse_MissingMark_RejectsParseError()
    {
        var result = ProviderEskap.Parse(Invoice(mark: ""), QrUri);

        Assert.True(result.IsProviderSupported);
        Assert.Equal("QrParseError", result.RejectReason);
    }

    [Theory]
    [InlineData("142.32€", 142.32)]
    [InlineData("1.70€", 1.70)]
    [InlineData("241,94€", 241.94)]
    [InlineData("300,00€", 300.00)]
    [InlineData("1.234,56€", 1234.56)]
    public void Parse_NumberFormats_HandledCorrectly(string total, double expected)
    {
        // Drive the parser through the total field (uses the same Normalize path as quantities).
        var result = ProviderEskap.Parse(Invoice(total: total), QrUri);
        Assert.Equal((decimal)expected, result.TotalValue);
    }

    [Fact]
    public void Parse_IssuerVatWithElPrefix_StripsToDigits()
    {
        var result = ProviderEskap.Parse(Invoice(issuerVat: "EL999000003"), QrUri);
        Assert.Equal("999000003", result.VatNumber);
        Assert.Equal("ESKAP_999000003", result.SerialNumber);
    }
}
