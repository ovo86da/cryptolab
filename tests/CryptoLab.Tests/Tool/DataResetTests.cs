// Pruebas de "reset" (T02): vuelve al estado inicial borrando solo las bases de data/
// (RF-02) y apunta al mismo archivo que usa el servidor de identidad.
using CryptoLab.Tool;

namespace CryptoLab.Tests.Tool;

public class DataResetTests
{
    [Fact]
    public void DeleteDatabases_DatabaseAndWalFiles_DeletesOnlyThem()
    {
        // RF-02 y RS-35: reset borra la base con sus archivos -wal y -shm (un -wal viejo
        // reaplicaría transacciones del ensayo anterior), y no toca nada más, en particular
        // un .key que alguien dejara en data/.
        using var temp = new TempDirectory();
        string[] databases = ["identity.db", "identity.db-wal", "identity.db-shm", "api.db"];
        foreach (var name in databases)
        {
            File.WriteAllText(Path.Combine(temp.Path, name), "x");
        }

        var keep = Path.Combine(temp.Path, "master.key");
        File.WriteAllText(keep, "clave-ficticia-de-prueba");
        var nested = Directory.CreateDirectory(Path.Combine(temp.Path, "sub")).FullName;
        File.WriteAllText(Path.Combine(nested, "other.db"), "x");

        var deleted = DataReset.DeleteDatabases(temp.Path);

        Assert.Equal(databases.Order(), deleted.Select(Path.GetFileName).Order());
        Assert.All(databases, name => Assert.False(File.Exists(Path.Combine(temp.Path, name))));
        Assert.Equal("clave-ficticia-de-prueba", File.ReadAllText(keep));
        Assert.True(File.Exists(Path.Combine(nested, "other.db")));
    }

    [Fact]
    public void DeleteDatabases_MissingDirectory_DeletesNothing()
    {
        using var temp = new TempDirectory();

        var deleted = DataReset.DeleteDatabases(Path.Combine(temp.Path, "data"));

        Assert.Empty(deleted);
    }

    [Fact]
    public void Components_IdentityConnectionString_PointsToResetDataPath()
    {
        // RF-02: si el servidor de identidad guardara su base en otra carpeta, reset no la
        // borraría y la demostración no volvería al estado inicial.
        var layout = RepositoryLayout.Find(AppContext.BaseDirectory)!;

        var identity = Components.All(layout, keysPath: null).Single(c => c.Name == "identity");

        var expected = Path.Combine(layout.DataPath, Components.IdentityDatabaseFileName);
        Assert.Equal($"DataSource={expected};Cache=Shared", identity.Environment["ConnectionStrings__DefaultConnection"]);
        Assert.False(identity.Environment.ContainsKey("CryptoLab__KeysPath"));
    }

    [Fact]
    public void Components_ApiConnectionString_PointsToResetDataPath()
    {
        // RF-02: la API guarda las cuentas en data/api.db. Si usara otra carpeta, reset
        // no la borraría y los saldos del ensayo anterior seguirían ahí.
        var layout = RepositoryLayout.Find(AppContext.BaseDirectory)!;

        var api = Components.All(layout, keysPath: null).Single(component => component.Name == "api");

        var expected = Path.Combine(layout.DataPath, Components.ApiDatabaseFileName);
        Assert.Equal($"DataSource={expected};Cache=Shared", api.Environment["ConnectionStrings__DefaultConnection"]);
    }
}
