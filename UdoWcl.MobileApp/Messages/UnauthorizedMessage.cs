using CommunityToolkit.Mvvm.Messaging.Messages;

namespace UdoWcl.MobileApp.Messages;

/// <summary>
/// Published by <see cref="Services.UdoWclMobileApiClient"/> whenever the API
/// returns HTTP 401. <see cref="AppShell"/> listens and forces a logout +
/// navigation to the login screen so the user never sees raw error strings.
/// </summary>
public sealed class UnauthorizedMessage : ValueChangedMessage<string>
{
    public UnauthorizedMessage() : base("HTTP 401 Unauthorized") { }
}
