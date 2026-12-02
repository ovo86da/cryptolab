// Autenticador de prueba: arma respuestas WebAuthn que el PasskeyHandler de Identity verifica (T08).
using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CryptoLab.Identity;

namespace CryptoLab.Tests.Identity;

/// <summary>
/// Credencial ES256. La firma es ECDSA P-256 en DER, que es lo que verifica
/// <c>CredentialPublicKey.Verify</c> (Identity 10.0, <c>DSASignatureFormat.Rfc3279DerSequence</c>).
/// </summary>
internal sealed class VirtualAuthenticator : IDisposable
{
    private readonly ECDsa _key;
    private readonly byte[] _coseKey;

    private VirtualAuthenticator(ECDsa key, byte[] coseKey, byte[] credentialId)
    {
        _key = key;
        _coseKey = coseKey;
        CredentialId = credentialId;
    }

    public byte[] CredentialId { get; }

    /// <summary>Id de usuario leído de las opciones de registro, en texto.</summary>
    public string? UserId { get; private set; }

    public static VirtualAuthenticator Create()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(false);
        var coseKey = EncodeCoseKey(parameters.Q.X!, parameters.Q.Y!);
        return new VirtualAuthenticator(key, coseKey, RandomNumberGenerator.GetBytes(16));
    }

    public string CreateAttestation(string creationOptionsJson, string origin, bool userVerified)
    {
        using var document = JsonDocument.Parse(creationOptionsJson);
        var root = document.RootElement;
        var challenge = root.GetProperty("challenge").GetString()!;
        UserId = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(root.GetProperty("user").GetProperty("id").GetString()!));
        var clientData = ClientData("webauthn.create", challenge, origin);
        var authData = AuthenticatorData(userVerified, includeAttestedCredential: true, signCount: 0);
        var attestation = AttestationObject(authData);
        return JsonSerializer.Serialize(new
        {
            id = Base64Url.EncodeToString(CredentialId),
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                attestationObject = Base64Url.EncodeToString(attestation),
                transports = new[] { "internal" },
            },
        });
    }

    public string CreateAssertion(
        string requestOptionsJson,
        string origin,
        bool userVerified,
        bool tamperSignature = false,
        uint signCount = 0)
    {
        using var document = JsonDocument.Parse(requestOptionsJson);
        var challenge = document.RootElement.GetProperty("challenge").GetString()!;
        var clientData = ClientData("webauthn.get", challenge, origin);
        // signCount 0, como una passkey sincronizada: el contador no tapa el replay del challenge (US-02 ❌8).
        var authData = AuthenticatorData(userVerified, includeAttestedCredential: false, signCount: signCount);
        var signature = Sign(authData, clientData);
        if (tamperSignature)
        {
            signature[^1] ^= 0x01;
        }

        return JsonSerializer.Serialize(new
        {
            id = Base64Url.EncodeToString(CredentialId),
            type = "public-key",
            clientExtensionResults = new { },
            response = new
            {
                clientDataJSON = Base64Url.EncodeToString(clientData),
                authenticatorData = Base64Url.EncodeToString(authData),
                signature = Base64Url.EncodeToString(signature),
                userHandle = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(UserId!)),
            },
        });
    }

    public void Dispose() => _key.Dispose();

    private byte[] AuthenticatorData(bool userVerified, bool includeAttestedCredential, uint signCount)
    {
        const byte UserPresent = 0x01;
        const byte UserVerified = 0x04;
        const byte AttestedCredentialData = 0x40;

        var rpIdHash = SHA256.HashData(Encoding.UTF8.GetBytes(PasskeyOptions.RelyingPartyId));
        byte flags = UserPresent;
        if (userVerified)
        {
            flags |= UserVerified;
        }

        if (!includeAttestedCredential)
        {
            var assertion = new byte[37];
            rpIdHash.CopyTo(assertion, 0);
            assertion[32] = flags;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(assertion.AsSpan(33), signCount);
            return assertion;
        }

        flags |= AttestedCredentialData;
        var credential = new byte[16 + 2 + CredentialId.Length + _coseKey.Length];
        var offset = 16;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(credential.AsSpan(offset), (ushort)CredentialId.Length);
        offset += 2;
        CredentialId.CopyTo(credential, offset);
        offset += CredentialId.Length;
        _coseKey.CopyTo(credential, offset);

        var registration = new byte[37 + credential.Length];
        rpIdHash.CopyTo(registration, 0);
        registration[32] = flags;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(registration.AsSpan(33), signCount);
        credential.CopyTo(registration, 37);
        return registration;
    }

    private byte[] Sign(byte[] authenticatorData, byte[] clientData)
    {
        var hash = SHA256.HashData(clientData);
        var signed = new byte[authenticatorData.Length + hash.Length];
        authenticatorData.CopyTo(signed, 0);
        hash.CopyTo(signed, authenticatorData.Length);
        return _key.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    private static byte[] ClientData(string type, string challenge, string origin)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            type,
            challenge,
            origin,
            crossOrigin = false,
        });
    }

    private static byte[] AttestationObject(byte[] authenticatorData)
    {
        // fmt, attStmt, authData: el lector de Identity acepta el mapa en cualquier orden.
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(3);
        writer.WriteTextString("fmt");
        writer.WriteTextString("none");
        writer.WriteTextString("attStmt");
        writer.WriteStartMap(0);
        writer.WriteEndMap();
        writer.WriteTextString("authData");
        writer.WriteByteString(authenticatorData);
        writer.WriteEndMap();
        return writer.Encode();
    }

    /// <summary>
    /// COSE_Key EC2 en CBOR canónico de CTAP2. Identity lee las etiquetas en el orden 1, 3, -1, -2, -3.
    /// </summary>
    private static byte[] EncodeCoseKey(byte[] x, byte[] y)
    {
        var writer = new CborWriter(CborConformanceMode.Ctap2Canonical);
        writer.WriteStartMap(5);
        writer.WriteInt32(1);
        writer.WriteInt32(2);
        writer.WriteInt32(3);
        writer.WriteInt32(-7);
        writer.WriteInt32(-1);
        writer.WriteInt32(1);
        writer.WriteInt32(-2);
        writer.WriteByteString(Coordinate(x));
        writer.WriteInt32(-3);
        writer.WriteByteString(Coordinate(y));
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] Coordinate(byte[] value)
    {
        const int Size = 32;
        if (value.Length == Size)
        {
            return value;
        }

        var padded = new byte[Size];
        value.CopyTo(padded, Size - value.Length);
        return padded;
    }
}
