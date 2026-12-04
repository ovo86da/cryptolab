// Cuentas de la sesión, para el inicio, el listado y los movimientos (RF-25, T18c).
using Microsoft.AspNetCore.Authentication;

namespace CryptoLab.Web;

/// <summary>Lee las cuentas del access token que guarda la web.</summary>
public static class AccountList
{
    /// <summary>
    /// Cuentas del sujeto, o un mensaje ya acotado si no hay token o el banco no respondió.
    /// </summary>
    public static async Task<(IReadOnlyList<BankAccount> Accounts, string? Error)> ReadAsync(
        HttpContext http,
        BankApiClient bank)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(bank);

        var token = await http.GetTokenAsync("access_token");
        if (token is null)
        {
            return ([], BankText.FormError("session"));
        }

        var result = await bank.ListAccountsAsync(token, http.RequestAborted);
        if (result.Status == 0)
        {
            return ([], BankText.FormError("bank"));
        }

        if (result.Body is null)
        {
            return ([], BankText.FormError("session"));
        }

        return (result.Body, null);
    }
}
