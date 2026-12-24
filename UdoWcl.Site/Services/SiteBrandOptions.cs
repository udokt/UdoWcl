namespace UdoWcl.Site.Services;

/// <summary>
/// Public brand of this deployment (bound to the "Brand" section). Store badges are hidden while
/// their URL is empty, so a deployment without published apps shows no broken links.
/// </summary>
public class SiteBrandOptions
{
    public string Name { get; set; } = "udo";
    public string Tagline { get; set; } = "Το πρόγραμμα επιβράβευσης που σας ανταμείβει για κάθε αγορά.";
    public string LogoUrl { get; set; } = "udo_logo.svg";
    public string IosStoreUrl { get; set; } = string.Empty;
    public string AndroidStoreUrl { get; set; } = string.Empty;

    public bool HasStoreLinks =>
        !string.IsNullOrWhiteSpace(IosStoreUrl) || !string.IsNullOrWhiteSpace(AndroidStoreUrl);
}
