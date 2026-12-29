using System.Security.Cryptography;
using System.Xml.Linq;
using DiscordBot.Core.Configuration;
using DiscordBot.Core.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DiscordBot.UnitTests;

public sealed class MasterKeyEncryptionTests
{
    private static readonly XElement _masterKey = new("masterKey", new XElement("value", "secret"));

    private static IOptions<BotOptions> OptionsWith(byte firstByte)
    {
        var key = new byte[32];
        key[0] = firstByte;
        return Options.Create(new BotOptions { EncryptionKey = Convert.ToBase64String(key) });
    }

    private static MasterKeyDecryptor CreateDecryptor(IOptions<BotOptions> options) =>
        new(new ServiceCollection().AddSingleton(options).BuildServiceProvider());

    [Fact]
    public void A_key_can_be_restored_and_is_not_readable_when_stored()
    {
        var stored = new MasterKeyEncryptor(OptionsWith(1)).Encrypt(_masterKey);

        Assert.Equal(typeof(MasterKeyDecryptor), stored.DecryptorType);
        Assert.DoesNotContain("secret", stored.EncryptedElement.ToString());
        Assert.True(XNode.DeepEquals(_masterKey, CreateDecryptor(OptionsWith(1)).Decrypt(stored.EncryptedElement)));
    }

    [Fact]
    public void Every_encryption_uses_a_new_nonce()
    {
        var encryptor = new MasterKeyEncryptor(OptionsWith(1));

        Assert.NotEqual(
            encryptor.Encrypt(_masterKey).EncryptedElement.Value, encryptor.Encrypt(_masterKey).EncryptedElement.Value);
    }

    [Fact]
    public void Another_key_or_changed_data_is_rejected()
    {
        var stored = new MasterKeyEncryptor(OptionsWith(1)).Encrypt(_masterKey).EncryptedElement;
        Assert.ThrowsAny<CryptographicException>(() => CreateDecryptor(OptionsWith(2)).Decrypt(stored));

        var data = Convert.FromBase64String(stored.Value);
        data[^1] ^= 1;
        stored.Element("value")!.Value = Convert.ToBase64String(data);
        Assert.ThrowsAny<CryptographicException>(() => CreateDecryptor(OptionsWith(1)).Decrypt(stored));
    }
}
