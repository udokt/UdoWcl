using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class EpsilonProviderTests
{
    private static readonly Uri QrUri = new("https://epsilondigital12.epsilonnet.gr/fd/00000000000000000000000000000001:156");

    [Fact]
    public void Parse_ReadsCustomerVat_StrippingElPrefixAndKeepingLeadingZero()
    {
        var result = ProviderEpsilon.Parse(InvoiceWithCustomer("EL099000002"), QrUri);

        Assert.Equal("099000002", result.MemberVatNumber);
        Assert.Equal("999000001", result.VatNumber);
        Assert.Equal("epsilonnet", result.Provider);
    }

    [Fact]
    public void Parse_LeavesCustomerVatNull_WhenCustomerPartyIsAbsent()
    {
        var result = ProviderEpsilon.Parse(InvoiceWithoutCustomer(), QrUri);

        Assert.Null(result.MemberVatNumber);
    }

    [Fact]
    public void Parse_ReadsLinesByElementName_EvenWithExtraElementsInTheLine()
    {
        var result = ProviderEpsilon.Parse(Receipt(), QrUri);

        Assert.Null(result.RejectReason);
        Assert.Equal("11.1", result.DocumentType);
        Assert.Equal(
            [
                // No VAT percentage: the gross amount is unknown, never assumed equal to the net.
                new ScanLine("CAR SHAMPOO", 2) { Unit = "H87", NetAmount = 17.33m },
                new ScanLine("DIESEL", 30.25)
                {
                    Unit = "LTR", NetAmount = 40.33m, VatPercent = 24m, VatAmount = 9.6792m, GrossAmount = 50.0092m
                }
            ],
            result.Lines);
        // Values used when the company has no fuel registry: the first line only.
        Assert.Equal("CAR SHAMPOO", result.FuelCode);
        Assert.Equal(2, result.Litres);
    }

    [Theory]
    [InlineData("1.1", null)]
    [InlineData("2.1", null)]
    [InlineData("11.1", null)]
    [InlineData("99.9", null)] // unknown types stay accepted
    [InlineData("5.1", "InvalidDocumentType")]
    [InlineData("5.2", "InvalidDocumentType")]
    [InlineData("11.4", "InvalidDocumentType")]
    public void Parse_RejectsOnlyCreditNotes(string docType, string? expected)
    {
        Assert.Equal(expected, ProviderEpsilon.Parse(Receipt(docType: docType), QrUri).RejectReason);
    }

    [Fact]
    public void Parse_UblCreditNoteTypeCode_IsRejected()
    {
        var xml = Receipt().Replace("<cbc:InvoiceTypeCode>380<", "<cbc:InvoiceTypeCode>381<");

        Assert.Equal("InvalidDocumentType", ProviderEpsilon.Parse(xml, QrUri).RejectReason);
    }

    [Fact]
    public void Parse_UnfamiliarDocumentId_IsAcceptedWithoutADocumentType()
    {
        var result = ProviderEpsilon.Parse(Receipt().Replace("999000001|28/12/2026|12|11.1|DEMO-A-13|1", "DEMO-1"), QrUri);

        Assert.Null(result.RejectReason);
        Assert.Null(result.DocumentType);
    }

    [Theory]
    [InlineData("EL999000001</cbc:CompanyID>", "</cbc:CompanyID>", "QrParseError")]
    [InlineData("2026-12-28", "", "QrParseError")]
    [InlineData("71.50", "0.00", "NonPositiveAmount")]
    public void Parse_RejectsMissingMandatoryData(string find, string replacement, string expected)
    {
        Assert.Equal(expected, ProviderEpsilon.Parse(Receipt().Replace(find, replacement), QrUri).RejectReason);
    }

    [Fact]
    public void Parse_BranchSerial_OnlyForConfiguredEpsilonIssuers()
    {
        string[] branchVats = ["999000001"];

        Assert.Equal("EPSILON_999000001", ProviderEpsilon.Parse(Receipt(), QrUri).SerialNumber);
        Assert.Equal("EPSILON_999000001_13", ProviderEpsilon.Parse(Receipt(), QrUri, branchVats: branchVats).SerialNumber);
        Assert.Equal("EPSILON_999000001", ProviderEpsilon.Parse(Receipt(), QrUri, branchVats: ["999000002"]).SerialNumber);
        Assert.Equal("PAROCHOS_999000001",
            ProviderEpsilon.Parse(Receipt(), QrUri, "parochos", "PAROCHOS", branchVats).SerialNumber);
    }

    [Fact]
    public void Parse_RefusesDocumentsWithADtd()
    {
        var xml = "<!DOCTYPE Invoice [<!ENTITY a \"b\">]>" + Receipt();

        Assert.Throws<System.Xml.XmlException>(() => ProviderEpsilon.Parse(xml, QrUri));
    }

    private static string Receipt(string docType = "11.1") => $"""
        <Invoice xmlns:cbc="urn:cbc" xmlns:cac="urn:cac">
          <cbc:ID>999000001|28/12/2026|12|{docType}|DEMO-A-13|1</cbc:ID>
          <cbc:IssueDate>2026-12-28</cbc:IssueDate>
          <cbc:InvoiceTypeCode>380</cbc:InvoiceTypeCode>
          <cac:AdditionalDocumentReference>
            <cbc:ID>400000000000001</cbc:ID>
            <cbc:DocumentDescription>##M.AR.K##</cbc:DocumentDescription>
          </cac:AdditionalDocumentReference>
          <cac:AccountingSupplierParty><cac:Party><cac:PartyTaxScheme>
            <cbc:CompanyID>EL999000001</cbc:CompanyID>
          </cac:PartyTaxScheme></cac:Party></cac:AccountingSupplierParty>
          <cac:LegalMonetaryTotal><cbc:PayableAmount currencyID="EUR">71.50</cbc:PayableAmount></cac:LegalMonetaryTotal>
          <cac:InvoiceLine>
            <cbc:ID>1</cbc:ID>
            <cbc:Note>extra element</cbc:Note>
            <cbc:InvoicedQuantity unitCode="H87">2</cbc:InvoicedQuantity>
            <cbc:LineExtensionAmount currencyID="EUR">17.33</cbc:LineExtensionAmount>
            <cac:Item><cbc:Name>CAR SHAMPOO</cbc:Name></cac:Item>
          </cac:InvoiceLine>
          <cac:InvoiceLine>
            <cbc:ID>2</cbc:ID>
            <cbc:InvoicedQuantity unitCode="LTR">30.25</cbc:InvoicedQuantity>
            <cbc:LineExtensionAmount currencyID="EUR">40.33</cbc:LineExtensionAmount>
            <cac:Item>
              <cbc:Name>DIESEL</cbc:Name>
              <cac:ClassifiedTaxCategory><cbc:Percent>24.00</cbc:Percent></cac:ClassifiedTaxCategory>
            </cac:Item>
          </cac:InvoiceLine>
        </Invoice>
        """;

    private static string InvoiceWithCustomer(string customerCompanyId) => $"""
        <Invoice xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:ID>999000001|13/10/2026|14|1.1|TDA-A-14|1545</cbc:ID>
          <cbc:IssueDate>2026-10-13</cbc:IssueDate>
          <cac:AccountingSupplierParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>EL999000001</cbc:CompanyID>
              </cac:PartyTaxScheme>
            </cac:Party>
          </cac:AccountingSupplierParty>
          <cac:AccountingCustomerParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>{customerCompanyId}</cbc:CompanyID>
              </cac:PartyTaxScheme>
            </cac:Party>
          </cac:AccountingCustomerParty>
          <cac:LegalMonetaryTotal>
            <cbc:PayableAmount currencyID="EUR">40.00</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
        </Invoice>
        """;

    private static string InvoiceWithoutCustomer() => """
        <Invoice xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:ID>999000001|13/10/2026|14|1.1|TDA-A-14|1545</cbc:ID>
          <cbc:IssueDate>2026-10-13</cbc:IssueDate>
          <cac:AccountingSupplierParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>EL999000001</cbc:CompanyID>
              </cac:PartyTaxScheme>
            </cac:Party>
          </cac:AccountingSupplierParty>
          <cac:LegalMonetaryTotal>
            <cbc:PayableAmount currencyID="EUR">40.00</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
        </Invoice>
        """;
}
