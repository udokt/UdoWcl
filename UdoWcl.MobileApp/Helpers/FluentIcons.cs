namespace UdoWcl.MobileApp.Helpers;

/// <summary>
/// Glyph constants for the Fluent System Icons font (registered as "FluentIcons").
///
/// SETUP (one-time):
/// 1. Download "FluentSystemIcons-Regular.ttf" from
///    https://github.com/microsoft/fluentui-system-icons/tree/main/fonts
/// 2. Drop it into <c>Resources/Fonts/</c>. It is auto-included by the existing
///    <c>&lt;MauiFont Include="Resources\Fonts\*" /&gt;</c> item in the .csproj.
/// 3. It is registered in <see cref="MauiProgram"/> as the alias "FluentIcons".
///
/// The codepoints below are taken from the font's official companion mapping
/// "FluentSystemIcons-Regular.json". Values above U+FFFF (e.g. Crown) use the
/// \U000FXXXX escape (supplementary plane). If a newer font revision shifts a
/// codepoint, update the value here.
/// </summary>
public static class FluentIcons
{
    // Quick actions
    public const string Gift     = "\uF456"; // ic_fluent_gift_24_regular            → Rewards
    public const string Ticket   = "\uED7D"; // ic_fluent_ticket_diagonal_24_regular → Coupons
    public const string Location = "\uF4F9"; // ic_fluent_location_24_regular        → Stores
    public const string History  = "\uF47F"; // ic_fluent_history_24_regular         → Activity

    // Hero / misc
    public const string QrCode   = "\uF635";     // ic_fluent_qr_code_24_regular       → Scan/earn
    public const string Star     = "\uF710";     // ic_fluent_star_24_regular          → points
    public const string ChevronRight = "\uF2B1"; // ic_fluent_chevron_right_24_regular
    public const string Crown    = "\U000F020F"; // ic_fluent_crown_24_regular         → tier (supplementary plane)

    // Bottom tab bar
    public const string Home     = "\uF481"; // ic_fluent_home_24_regular   → Home tab
    public const string Person   = "\uF5BE"; // ic_fluent_person_24_regular → Profile tab
    public const string Map      = "\uF52E"; // ic_fluent_map_24_regular    → Map tab
}
