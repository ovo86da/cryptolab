// API de CryptoLab: cuentas y transferencias (ADR 0001). En T01 solo existe el
// proyecto; la validación del token y los endpoints de openapi.yaml llegan en T13.
var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.Run();
