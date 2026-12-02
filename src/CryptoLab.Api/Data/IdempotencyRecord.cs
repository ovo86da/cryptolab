// Resultado guardado de una clave de idempotencia (RF-28, RS-29).
namespace CryptoLab.Api.Data;

/// <summary>Lo que ya respondió la API para una clave de este usuario.</summary>
/// <remarks>
/// El índice único es (usuario, clave): la misma clave de otro usuario no lee esta fila
/// (US-20 ❌5). El hash cubre origen, destino y monto, no el JSON tal cual llegó.
/// </remarks>
public sealed class IdempotencyRecord
{
    /// <summary>Identificador de la fila.</summary>
    public Guid Id { get; set; }

    /// <summary>El <c>sub</c> que envió la clave.</summary>
    public string OwnerSubject { get; set; } = "";

    /// <summary>La clave que generó la web al mostrar la confirmación.</summary>
    public Guid Key { get; set; }

    /// <summary>SHA-256 de origen, destino y monto.</summary>
    public byte[] RequestHash { get; set; } = [];

    /// <summary>Código HTTP del resultado guardado, éxito o rechazo de negocio.</summary>
    public int StatusCode { get; set; }

    /// <summary><c>application/json</c> o <c>application/problem+json</c>.</summary>
    public string ContentType { get; set; } = "";

    /// <summary>Cuerpo que se vuelve a enviar, sin evaluar otra vez (US-20, punto 2).</summary>
    public string ResponseJson { get; set; } = "";

    /// <summary>Cuándo se guardó, en UTC. A las 24 horas la clave deja de valer (RS-29).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
