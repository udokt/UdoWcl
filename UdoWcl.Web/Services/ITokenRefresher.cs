using System.Threading.Tasks;

namespace UdoWcl.Web.Services;

public interface ITokenRefresher
{
    /// <summary>
    /// Attempts to refresh the access token using the stored refresh token.
    /// Returns the new access token if successful, or null on failure.
    /// </summary>
    Task<string?> TryRefreshAsync();
}
