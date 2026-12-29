using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using DiscordBot.Core.Configuration;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace DiscordBot.Core.Security;

/// <summary>
/// Encrypts the master keys of ASP.NET Core Data Protection with ENCRYPTION_KEY (AES-256-GCM), so that a database
/// backup alone is not enough to read sessions and Discord tokens.
/// </summary>
public sealed class MasterKeyEncryptor(IOptions<BotOptions> options) : IXmlEncryptor
{
    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var plaintext = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var data = MasterKeyCipher.Encrypt(options.Value.EncryptionKey, plaintext);
        CryptographicOperations.ZeroMemory(plaintext);
        return new EncryptedXmlInfo(
            new XElement("encryptedKey", new XElement("value", Convert.ToBase64String(data))),
            typeof(MasterKeyDecryptor));
    }
}

/// <summary>Created by Data Protection, which requires exactly this constructor.</summary>
public sealed class MasterKeyDecryptor(IServiceProvider services) : IXmlDecryptor
{
    /// <exception cref="CryptographicException">ENCRYPTION_KEY was changed. Data Protection then creates a new key.</exception>
    public XElement Decrypt(XElement encryptedElement)
    {
        var data = Convert.FromBase64String((string)encryptedElement.Element("value")!);
        var key = services.GetRequiredService<IOptions<BotOptions>>().Value.EncryptionKey;
        return XElement.Parse(Encoding.UTF8.GetString(MasterKeyCipher.Decrypt(key, data)));
    }
}

/// <summary>Format: nonce, tag, encrypted data.</summary>
internal static class MasterKeyCipher
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static byte[] Encrypt(string key, ReadOnlySpan<byte> plaintext)
    {
        var data = new byte[NonceSize + TagSize + plaintext.Length];
        var nonce = data.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(Convert.FromBase64String(key), TagSize);
        aes.Encrypt(nonce, plaintext, data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize));
        return data;
    }

    public static byte[] Decrypt(string key, ReadOnlySpan<byte> data)
    {
        if (data.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The stored key is incomplete.");
        }

        var plaintext = new byte[data.Length - NonceSize - TagSize];
        using var aes = new AesGcm(Convert.FromBase64String(key), TagSize);
        aes.Decrypt(data[..NonceSize], data[(NonceSize + TagSize)..], data.Slice(NonceSize, TagSize), plaintext);
        return plaintext;
    }
}
