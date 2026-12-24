using UdoWcl.ApiService.EngineNo9;

namespace UdoWcl.Tests;

public class EpsilonProviderTests
{
    private static readonly Uri QrUri = new("https://epsilondigital12.epsilonnet.gr/fd/4dda78e5f4a44c8b6b9808df24b9ea2b:156");

    [Fact]
    public void Parse_ReadsCustomerVat_StrippingElPrefixAndKeepingLeadingZero()
    {
        var result = ProviderEpsilon.Parse(InvoiceWithCustomer("EL090041666"), QrUri);

        Assert.Equal("090041666", result.MemberVatNumber);
        Assert.Equal("800383672", result.VatNumber);
        Assert.Equal("epsilonnet", result.Provider);
    }

    [Fact]
    public void Parse_LeavesCustomerVatNull_WhenCustomerPartyIsAbsent()
    {
        var result = ProviderEpsilon.Parse(InvoiceWithoutCustomer(), QrUri);

        Assert.Null(result.MemberVatNumber);
    }

    private static string InvoiceWithCustomer(string customerCompanyId) => $"""
        <Invoice xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2">
          <cbc:ID>800383672|13/10/2026|14|1.1|TDA-A-14|1545</cbc:ID>
          <cbc:IssueDate>2026-10-13</cbc:IssueDate>
          <cac:AccountingSupplierParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>EL800383672</cbc:CompanyID>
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
          <cbc:ID>800383672|13/10/2026|14|1.1|TDA-A-14|1545</cbc:ID>
          <cbc:IssueDate>2026-10-13</cbc:IssueDate>
          <cac:AccountingSupplierParty>
            <cac:Party>
              <cac:PartyTaxScheme>
                <cbc:CompanyID>EL800383672</cbc:CompanyID>
              </cac:PartyTaxScheme>
            </cac:Party>
          </cac:AccountingSupplierParty>
          <cac:LegalMonetaryTotal>
            <cbc:PayableAmount currencyID="EUR">40.00</cbc:PayableAmount>
          </cac:LegalMonetaryTotal>
        </Invoice>
        """;
}
