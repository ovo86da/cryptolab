// Desafío de step-up de una transferencia (T15, RS-18). No es el resultado de la clave:
// el mismo Idempotency-Key vuelve con el access token nuevo (oidc-client-registration.md §6).
namespace CryptoLab.Api.Data;

/// <summary>Pedido de reautenticación ligado a una operación concreta.</summary>
/// <remarks>
/// Guarda el usuario, la clave de idempotencia, el hash de origen, destino y monto, y la hora.
/// La prueba que lo cumple es un <c>auth_time</c> posterior a esa hora. Si el destino o el
/// monto cambian, el hash no coincide y este desafío no sirve (RS-18).
/// </remarks>
public sealed class StepUpChallenge
{
    /// <summary>Identificador de la fila.</summary>
    public Guid Id { get; set; }

    /// <summary>El <c>sub</c> del access token. Un desafío de otro usuario no se reutiliza.</summary>
    public string OwnerSubject { get; set; } = "";

    /// <summary>La clave con la que se pidió la transferencia.</summary>
    public Guid Key { get; set; }

    /// <summary>SHA-256 de origen, destino y monto. El mismo que la idempotencia (RS-18, RS-29).</summary>
    public byte[] RequestHash { get; set; } = [];

    /// <summary>
    /// Hora del primer 401 de esta operación, en UTC. No se adelanta en un 401 posterior:
    /// si no, la reautenticación que ya ocurrió dejaría de ser posterior.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }
}
