using System;
using System.Security.Cryptography;
using System.Text.Json;
using PeachPied.WordPress.Standard.Resources;

namespace PeachPied.WordPress.Standard.Internal;

static class Keys
{

	/// <summary>
	/// Gets our private key.
	/// </summary>
	private static RSAParameters PublicKey
	{
		get
		{
			if (!_publicKey.HasValue)
			{
				_publicKey = JsonSerializer.Deserialize<RSAParameters>(Resource.PublicKey, new JsonSerializerOptions
				{
					IncludeFields = true,
				});
			}

			return _publicKey.Value;
		}
	}

	private static RSAParameters? _publicKey;

	public static byte[] EncryptData(byte[] bytes)
	{
		using (var rsa = new RSACryptoServiceProvider())
		{
			rsa.ImportParameters(PublicKey);
			return rsa.Encrypt(bytes, RSAEncryptionPadding.Pkcs1);
		}
	}

	public static bool VerifyData(byte[]/*!*/data, byte[] signature)
	{
		if (data == null) throw new ArgumentException();

		using (var rsa = new RSACryptoServiceProvider())
		{
			rsa.ImportParameters(PublicKey);
			return rsa.VerifyData(data, SHA256.Create(), signature);
		}
	}
}