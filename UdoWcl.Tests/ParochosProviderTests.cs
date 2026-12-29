using System.Net;
using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class ParochosProviderTests
{
    // Parochos (Epsilon Net platform) receipt XML trimmed to the nodes the parser reads; identifiers are made up.
    private const string ParochosXml = """
        <Invoice xmlns:cbc="urn:cbc" xmlns:cac="urn:cac">
          <cbc:ID>999000005|02/10/2026|0|1.1|ΔΑΤK00|9820</cbc:ID>
          <cbc:IssueDate>2026-10-02</cbc:IssueDate>
          <cac:AdditionalDocumentReference>
            <cbc:ID>400000000000002</cbc:ID>
            <cbc:DocumentDescription>##M.AR.K##</cbc:DocumentDescription>
          </cac:AdditionalDocumentReference>
          <cac:AccountingCustomerParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>EL099000006</cbc:CompanyID>
              </cac:PartyTaxScheme>
            </cac:Party>
          </cac:AccountingCustomerParty>
          <cac:LegalMonetaryTotal>
            <cbc:PayableAmount currencyID="EUR">50.00</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
          <cac:InvoiceLine>
            <cbc:ID>1</cbc:ID>
            <cbc:InvoicedQuantity unitCode="LTR">22.23</cbc:InvoicedQuantity>
            <cbc:LineExtensionAmount currencyID="EUR">40.32</cbc:LineExtensionAmount>
            <cac:Item>
              <cbc:Name>UNLEADED 95</cbc:Name>
            </cac:Item>
          </cac:InvoiceLine>
        </Invoice>
        """;

    [Fact]
    public async Task ParseAsync_Parochos_TagsProviderAndSerialDistinctly()
    {
        var qrUri = new Uri("https://srv3.parochos.gr/fd/00000000000000000000000000000002:3");
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ParochosXml)
        });
        using var client = new HttpClient(handler);

        var result = await ProviderEpsilon.ParseAsync(qrUri, client, default, "parochos", "PAROCHOS");

        Assert.True(result.IsProviderSupported);
        Assert.Equal("parochos", result.Provider);
        Assert.Equal("PAROCHOS_099000006", result.SerialNumber);
        Assert.Equal("099000006", result.VatNumber);
        Assert.Equal("400000000000002", result.TransactionId);
        Assert.Equal(50.00m, result.TotalValue);
        Assert.Equal(22.23, result.Litres, 2);
        Assert.Equal("UNLEADED 95", result.FuelCode);
    }

    [Fact]
    public async Task ParseAsync_Parochos_WithoutMark_RejectsAsNotSentInsteadOfUsingVatAsId()
    {
        var qrUri = new Uri("https://srv3.parochos.gr/fd/00000000000000000000000000000003:3");
        var xmlWithoutMark = ParochosXml.Replace("400000000000002", "UNUSED")
            .Replace("##M.AR.K##", "##OTHER##");
        xmlWithoutMark = System.Text.RegularExpressions.Regex.Replace(
            xmlWithoutMark,
            @"<cac:AdditionalDocumentReference>.*?</cac:AdditionalDocumentReference>",
            "<cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme>",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        var handler = new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(xmlWithoutMark)
        });
        using var client = new HttpClient(handler);

        var result = await ProviderEpsilon.ParseAsync(qrUri, client, default, "parochos", "PAROCHOS");

        Assert.True(result.IsProviderSupported);
        Assert.Equal("ReceiptNotSent", result.RejectReason);
        Assert.NotEqual("VAT", result.TransactionId);
        Assert.Equal(string.Empty, result.TransactionId);
    }
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
