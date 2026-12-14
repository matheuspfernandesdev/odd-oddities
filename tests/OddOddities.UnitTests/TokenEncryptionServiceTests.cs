using System.Security.Cryptography;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Adapters;

namespace OddOddities.UnitTests;

public class TokenEncryptionServiceTests
{
    private const string RawKey = "0123456789abcdef0123456789abcdef"; // exactly 32 characters

    private static readonly string Base64Key =
        Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    private static TokenEncryptionService Create(string? key)
        => new(
            Options.Create(new TokenEncryptionConfiguration { Key = key! }),
            NullLogger<TokenEncryptionService>.Instance);

    [Fact]
    public void EncryptDecrypt_32CharacterKey_RoundTrips()
    {
        var service = Create(RawKey);

        var cipher = service.Encrypt("IGAA-secret-token");

        cipher.Should().NotContain("IGAA-secret-token");
        service.Decrypt(cipher).Should().Be("IGAA-secret-token");
    }

    [Fact]
    public void EncryptDecrypt_Base64KeyOf32Bytes_RoundTrips()
    {
        var service = Create(Base64Key);

        var cipher = service.Encrypt("IGAA-secret-token");

        service.Decrypt(cipher).Should().Be("IGAA-secret-token");
    }

    [Fact]
    public void Encrypt_SamePlaintextTwice_ProducesDifferentCiphertexts()
    {
        var service = Create(RawKey);

        service.Encrypt("token").Should().NotBe(service.Encrypt("token"));
    }

    [Fact]
    public void Decrypt_WithDifferentKey_Throws()
    {
        var cipher = Create(RawKey).Encrypt("token");

        var act = () => Create(Base64Key).Decrypt(cipher);

        act.Should().Throw<CryptographicException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("too-short")]
    [InlineData("0123456789abcdef0123456789abcdef0")] // 33 characters
    public void Encrypt_InvalidKey_ThrowsOnUseButNotOnConstruction(string? key)
    {
        var construct = () => Create(key);
        construct.Should().NotThrow();

        var act = () => Create(key).Encrypt("token");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Encrypt_InvalidKey_DoesNotLeakTheKeyInTheMessage()
    {
        const string invalidKey = "0123456789abcdef0123456789abcdef0"; // 33 characters

        var act = () => Create(invalidKey).Encrypt("token");

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().NotContain(invalidKey);
    }
}
