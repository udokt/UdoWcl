namespace UdoWcl.ApiService.Options;

/// <summary>
/// The brand members see in SMS and email texts. The defaults are the product's own brand
/// (used for demos); each customer server overrides them with Brand__Name, Brand__SupportEmail
/// and Brand__WebsiteUrl environment variables. Never hard-code a customer's brand in a text.
/// </summary>
public class BrandOptions
{
    public string Name { get; set; } = "udo";
    public string SupportEmail { get; set; } = "support@udo.gr";
    public string WebsiteUrl { get; set; } = "https://udo.gr";
}
