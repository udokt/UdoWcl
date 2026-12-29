namespace UdoWcl.ApiService.Options;

/// <summary>Per-deployment receipt parsing settings, bound from the <c>ReceiptProviders</c> section.</summary>
public class ReceiptProviderOptions
{
    public const string SectionName = "ReceiptProviders";

    /// <summary>
    /// Issuer VAT numbers (no EL prefix) whose branches share one VAT on Epsilon Net. Their tax-machine
    /// serial is <c>EPSILON_{vat}_{NN}</c>, where NN is the last two digits of the document series;
    /// every other issuer uses <c>EPSILON_{vat}</c>. Adding or removing a VAT changes the serial its
    /// receipts resolve to, so the registered tax machines must be updated at the same time.
    /// </summary>
    public List<string> EpsilonBranchVats { get; set; } = [];
}
