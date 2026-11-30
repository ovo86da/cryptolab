// Pruebas del contenedor de Mailpit que levanta "up" (T02): el correo se queda en la
// máquina (RNF-10, RNF-12; US-21 ❌5).
using CryptoLab.Tool;

namespace CryptoLab.Tests.Tool;

public class MailpitTests
{
    [Fact]
    public void RunArguments_PublishedPorts_OnlyOnLoopback()
    {
        // US-21 ❌5 y RNF-10: alguien en la red del aula intenta abrir la interfaz de Mailpit
        // (puerto 8025) para leer los correos de restablecimiento de otro, o usar el SMTP.
        // Cada puerto publicado debe estar atado a 127.0.0.1; un "-p 8025:8025" lo expondría
        // en todas las interfaces.
        var arguments = Mailpit.RunArguments();

        var published = arguments
            .Select((value, index) => (value, index))
            .Where(item => item.value is "--publish" or "-p")
            .Select(item => arguments[item.index + 1])
            .ToList();
        Assert.Equal(["127.0.0.1:1025:1025", "127.0.0.1:8025:8025"], published);
        Assert.DoesNotContain(arguments, a => a.StartsWith("--publish=", StringComparison.Ordinal) || a is "-P" or "--publish-all" or "--network=host");
        Assert.DoesNotContain("host", arguments);
    }

    [Fact]
    public void RunArguments_NoRelayConfigured_MailStaysInMailpit()
    {
        // US-21 ❌5: un correo de la app no debe llegar a un servidor real. Mailpit solo lo
        // reenvía si se le configura un relay (--smtp-relay-* o MP_SMTP_RELAY_*); sin eso,
        // lo guarda y nada más.
        var arguments = Mailpit.RunArguments();

        Assert.DoesNotContain(arguments, a => a.Contains("relay", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(arguments, a => a is "-e" or "--env" or "--env-file" || a.StartsWith("--env", StringComparison.Ordinal));
    }

    [Fact]
    public void Image_IsPinnedByDigest()
    {
        // RNF-10: si alguien mueve la etiqueta v1.34.0 en el registro, Docker no debe bajar
        // otra imagen; el digest la fija.
        Assert.Matches(@"^axllent/mailpit:v1\.34\.0@sha256:[0-9a-f]{64}$", Mailpit.Image);
        Assert.Equal(Mailpit.Image, Mailpit.RunArguments()[^1]);
    }
}
