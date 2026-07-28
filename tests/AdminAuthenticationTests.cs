using Microsoft.Extensions.Options;
using VideoMaker.Web.Configuration;
using VideoMaker.Web.Security;

namespace VideoMaker.Tests;

public sealed class AdminAuthenticationTests
{
    [Fact]
    public void Hash_round_trip_accepts_only_the_original_password()
    {
        var hash = AdminPasswordHasher.Hash("uma senha longa de teste");

        Assert.StartsWith("pbkdf2-sha256$", hash);
        Assert.True(AdminPasswordHasher.Verify(
            "uma senha longa de teste",
            hash));
        Assert.False(AdminPasswordHasher.Verify("senha errada", hash));
        Assert.DoesNotContain("uma senha longa de teste", hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto-inválido")]
    [InlineData("pbkdf2-sha256$0$abc$def")]
    [InlineData("pbkdf2-sha256$210000$%%%$%%%")]
    public void Verify_rejects_invalid_hashes_without_throwing(string hash)
    {
        Assert.False(AdminPasswordHasher.Verify("senha", hash));
    }

    [Fact]
    public void Credential_validator_requires_both_exact_credentials()
    {
        var options = Options.Create(new AdminAuthOptions
        {
            Username = "operador",
            PasswordHash = AdminPasswordHasher.Hash("senha correta")
        });
        var validator = new AdminCredentialValidator(options);

        Assert.True(validator.IsConfigured);
        Assert.True(validator.Validate("operador", "senha correta"));
        Assert.False(validator.Validate("OPERADOR", "senha correta"));
        Assert.False(validator.Validate("operador", "senha errada"));
    }

    [Fact]
    public void Credential_validator_stays_closed_when_hash_is_missing()
    {
        var validator = new AdminCredentialValidator(
            Options.Create(new AdminAuthOptions
            {
                Username = "admin",
                PasswordHash = ""
            }));

        Assert.False(validator.IsConfigured);
        Assert.False(validator.Validate("admin", "qualquer valor"));
    }

    [Fact]
    public void Public_site_builds_canonical_urls_without_duplicate_slashes()
    {
        var options = new PublicSiteOptions
        {
            PublicDomain = "https://videos.example/"
        };

        Assert.Equal(
            "https://videos.example/privacidade",
            options.GetCanonicalUrl("privacidade"));
    }
}
