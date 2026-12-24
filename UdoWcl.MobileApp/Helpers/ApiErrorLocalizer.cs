using UdoWcl.MobileApp.Resources.Strings;

namespace UdoWcl.MobileApp.Helpers;

public static class ApiErrorLocalizer
{
    public static string Localize(string? code)
    {
        var key = ApiErrorKeys.ForCode(code);
        return AppResources.ResourceManager.GetString(key, AppResources.Culture)
            ?? AppResources.ApiError_Generic;
    }
}
