// Herramienta local (T02): el contenedor de Mailpit que levanta "up", el buzón local
// que captura todo el correo de la app para que no salga de la máquina (RNF-12).
namespace CryptoLab.Tool;

/// <summary>
/// Cómo se ejecuta Mailpit en Docker.
/// </summary>
public static class Mailpit
{
    /// <summary>
    /// Imagen fijada por etiqueta y por el digest del índice multiplataforma (RNF-10). El
    /// digest evita que una etiqueta movida en el registro cambie lo que corre en clase.
    /// Fuente: bitácora, 2026-11-29, "Correo" (verificado con <c>docker buildx imagetools inspect</c>).
    /// </summary>
    public const string Image =
        "axllent/mailpit:v1.34.0@sha256:23a2ef85bc50853ab3093645d1d64679afd8887e89da5e48a88940c172591a4e";

    /// <summary>Nombre fijo del contenedor, para poder detenerlo y reemplazarlo.</summary>
    public const string ContainerName = "cryptolab-mailpit";

    /// <summary>Puerto SMTP (oidc-client-registration.md §1).</summary>
    public const int SmtpPort = 1025;

    /// <summary>Puerto de la interfaz web y de la API que leen las pruebas E2E (oidc-client-registration.md §1).</summary>
    public const int HttpPort = 8025;

    /// <summary>
    /// Argumentos de <c>docker</c> para arrancar Mailpit.
    /// </summary>
    /// <remarks>
    /// Los puertos se publican solo en <c>127.0.0.1</c>: con <c>-p 1025:1025</c> Docker
    /// escucharía en todas las interfaces y cualquiera en la red del aula leería los correos
    /// de restablecimiento (RNF-10). No se pasa ninguna opción de reenvío
    /// (<c>--smtp-relay-*</c> ni <c>MP_SMTP_RELAY_*</c>): sin ella Mailpit solo guarda el
    /// correo y no lo entrega fuera de la máquina (RNF-12, US-21 ❌5).
    /// </remarks>
    public static IReadOnlyList<string> RunArguments() =>
    [
        "run", "--detach", "--rm",
        "--name", ContainerName,
        "--publish", $"127.0.0.1:{SmtpPort}:{SmtpPort}",
        "--publish", $"127.0.0.1:{HttpPort}:{HttpPort}",
        Image,
    ];

    /// <summary>Argumentos de <c>docker</c> para quitar un contenedor anterior con el mismo nombre.</summary>
    public static IReadOnlyList<string> RemoveArguments() => ["rm", "--force", ContainerName];
}
