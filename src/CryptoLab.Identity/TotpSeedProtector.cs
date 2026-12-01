// Sobre de la semilla TOTP: AES-GCM con clave de datos, y esa clave con master.key (T07, RS-07).
using System.Security.Cryptography;
using System.Text;
using CryptoLab.Common;
using CryptoLab.Identity.Data;
using Microsoft.EntityFrameworkCore;

namespace CryptoLab.Identity;

/// <summary>Cifra y descifra la semilla TOTP. El dato asociado es el id del usuario.</summary>
/// <remarks>
/// Formato: <c>totp1:&lt;versión&gt;:&lt;base64(nonce || tag || cifrado)&gt;</c>.
/// Nonce de 96 bits y tag de 128 bits (NIST SP 800-38D §8.2). El dato asociado es el id:
/// copiar el cifrado a otra fila no descifra (US-22 ❌10, RS-07).
/// La clave de datos se genera una vez y se guarda envuelta. No es un archivo <c>.key</c>:
/// si falta <c>master.key</c>, el arranque ya se negó (RS-35) y aquí no se inventa otra.
/// </remarks>
public sealed class TotpSeedProtector
{
    private const string Prefix = "totp1";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Version = 1;

    private readonly TotpDataKeyRing _ring;
    private readonly ApplicationDbContext _db;
    private readonly LabKeyHolder _keys;

    /// <summary>Crea el protector con el anillo, la base y la clave maestra ya cargada.</summary>
    public TotpSeedProtector(TotpDataKeyRing ring, ApplicationDbContext db, LabKeyHolder keys)
    {
        _ring = ring;
        _db = db;
        _keys = keys;
    }

    /// <summary>Clave de datos vigente. Hace falta para el hash de los códigos de recuperación.</summary>
    public byte[] DataKey => _ring.Current(_db, Master());

    /// <summary>Cifra la semilla en claro para esa fila.</summary>
    public string Protect(string userId, string plaintext)
    {
        RequireUserId(userId);
        var key = DataKey;
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plain.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, AssociatedData(userId));
        return $"{Prefix}:{Version}:{Convert.ToBase64String([.. nonce, .. tag, .. cipher])}";
    }

    /// <summary>Descifra la semilla. Falso si el sobre es de otra fila, está alterado o no se entiende.</summary>
    public bool TryUnprotect(string userId, string stored, out string plaintext)
    {
        plaintext = "";
        if (string.IsNullOrEmpty(userId))
        {
            return false;
        }

        var parts = stored.Split(':');
        if (parts.Length != 3 || parts[0] != Prefix || !int.TryParse(parts[1], out var version) || version != Version)
        {
            return false;
        }

        byte[] blob;
        try
        {
            blob = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (blob.Length < NonceSize + TagSize)
        {
            return false;
        }

        var plain = new byte[blob.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(DataKey, TagSize);
            aes.Decrypt(
                blob.AsSpan(0, NonceSize),
                blob.AsSpan(NonceSize + TagSize),
                blob.AsSpan(NonceSize, TagSize),
                plain,
                AssociatedData(userId));
        }
        catch (AuthenticationTagMismatchException)
        {
            // Otra fila o un sobre tocado. No se distingue: el llamador lo ve como "sin semilla".
            return false;
        }

        plaintext = Encoding.UTF8.GetString(plain);
        return true;
    }

    private byte[] Master() =>
        _keys.Current?.Master ?? throw new InvalidOperationException("No está cargada la clave maestra.");

    private static byte[] AssociatedData(string userId) => Encoding.UTF8.GetBytes(userId);

    private static void RequireUserId(string userId)
    {
        if (string.IsNullOrEmpty(userId))
        {
            throw new InvalidOperationException("La semilla TOTP necesita el id del usuario.");
        }
    }
}

/// <summary>Clave de datos descifrada, una por proceso. La fila envuelta vive en la base.</summary>
public sealed class TotpDataKeyRing
{
    private const int KeyBytes = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Version = 1;

    private readonly Lock _gate = new();
    private byte[]? _key;

    /// <summary>Devuelve la clave de datos. La crea y la envuelve si la base todavía no tiene una.</summary>
    public byte[] Current(ApplicationDbContext db, byte[] master)
    {
        lock (_gate)
        {
            if (_key is not null)
            {
                return _key;
            }

            var row = db.TotpDataKeys.AsNoTracking().SingleOrDefault(item => item.Version == Version);
            if (row is null)
            {
                var created = RandomNumberGenerator.GetBytes(KeyBytes);
                db.TotpDataKeys.Add(new TotpDataKey
                {
                    Version = Version,
                    WrappedKey = Wrap(master, created),
                });
                try
                {
                    db.SaveChanges();
                }
                catch (DbUpdateException)
                {
                    // Otro arranque escribió la fila primero. Se usa esa, no la que se acaba de generar.
                    foreach (var entry in db.ChangeTracker.Entries<TotpDataKey>().ToList())
                    {
                        entry.State = EntityState.Detached;
                    }

                    row = db.TotpDataKeys.AsNoTracking().Single(item => item.Version == Version);
                    created = Unwrap(master, row.WrappedKey);
                }

                _key = created;
                return _key;
            }

            _key = Unwrap(master, row.WrappedKey);
            return _key;
        }
    }

    private static byte[] Wrap(byte[] master, byte[] dataKey)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[dataKey.Length];
        using var aes = new AesGcm(master, TagSize);
        // El dato asociado separa este sobre del de una semilla: no se pueden intercambiar.
        aes.Encrypt(nonce, dataKey, cipher, tag, Encoding.UTF8.GetBytes("CryptoLab.TotpDataKey|1"));
        return [.. nonce, .. tag, .. cipher];
    }

    private static byte[] Unwrap(byte[] master, byte[] wrapped)
    {
        var plain = new byte[wrapped.Length - NonceSize - TagSize];
        using var aes = new AesGcm(master, TagSize);
        aes.Decrypt(
            wrapped.AsSpan(0, NonceSize),
            wrapped.AsSpan(NonceSize + TagSize),
            wrapped.AsSpan(NonceSize, TagSize),
            plain,
            Encoding.UTF8.GetBytes("CryptoLab.TotpDataKey|1"));
        return plain;
    }
}
