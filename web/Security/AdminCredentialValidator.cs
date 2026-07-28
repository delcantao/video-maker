using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace VideoMaker.Web.Security;

public sealed class AdminCredentialValidator(
    IOptions<AdminAuthOptions> options)
{
    private readonly AdminAuthOptions _options = options.Value;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Username) &&
        !string.IsNullOrWhiteSpace(_options.PasswordHash);

    public bool Validate(string? username, string? password)
    {
        if (!IsConfigured ||
            string.IsNullOrEmpty(username) ||
            string.IsNullOrEmpty(password))
        {
            return false;
        }

        var expectedUsername = Encoding.UTF8.GetBytes(_options.Username);
        var suppliedUsername = Encoding.UTF8.GetBytes(username);
        var usernameMatches =
            expectedUsername.Length == suppliedUsername.Length &&
            CryptographicOperations.FixedTimeEquals(
                expectedUsername,
                suppliedUsername);
        var passwordMatches = AdminPasswordHasher.Verify(
            password,
            _options.PasswordHash);
        return usernameMatches && passwordMatches;
    }
}
