// Página de ataque de la demostración. Sirve solo archivos estáticos de wwwroot;
// las páginas de CSRF, clickjacking y passkey con origin incorrecto llegan en T19.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.Run();
