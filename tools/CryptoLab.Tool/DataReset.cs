// Herramienta local (T02): "reset" vuelve al estado inicial (RF-02) borrando las bases
// de data/. Cada componente las vuelve a crear con su seed al arrancar en Development.
namespace CryptoLab.Tool;

/// <summary>
/// Borra las bases SQLite locales.
/// </summary>
public static class DataReset
{
    // La base y sus archivos auxiliares del modo WAL; si quedara un -wal viejo, SQLite
    // podría reaplicar transacciones del ensayo anterior sobre la base nueva.
    private static readonly string[] DatabasePatterns = ["*.db", "*.db-shm", "*.db-wal"];

    /// <summary>
    /// Borra los archivos de base de datos de <paramref name="dataPath"/>, sin entrar en subcarpetas.
    /// </summary>
    /// <remarks>
    /// Solo borra bases: no toca ningún otro archivo, y los <c>.key</c> viven fuera del
    /// repositorio (RS-35), así que el estado inicial nunca pierde las claves.
    /// </remarks>
    /// <returns>Las rutas borradas.</returns>
    public static IReadOnlyList<string> DeleteDatabases(string dataPath)
    {
        if (!Directory.Exists(dataPath))
        {
            return [];
        }

        var deleted = new List<string>();
        foreach (var path in DatabasePatterns.SelectMany(pattern => Directory.EnumerateFiles(dataPath, pattern)).Distinct().ToList())
        {
            File.Delete(path);
            deleted.Add(path);
        }

        return deleted;
    }
}
