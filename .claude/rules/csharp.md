---
paths: ['src/**/*.cs', 'tools/**/*.cs', 'tests/**/*.cs']
---

# Código C#

- Montos siempre en centavos como `long`, nunca `double` ni `decimal` (RS-26).
- Fechas en UTC. La hora se toma de `TimeProvider` inyectado, nunca de `DateTime.Now` o `DateTime.UtcNow`, para poder controlar el reloj en las pruebas.
- SQL solo con parámetros (EF Core o consultas parametrizadas); nunca concatenando texto.
- Logging estructurado: los datos del usuario van como parámetros del mensaje, nunca concatenados (RS-40). Nunca se registra un secreto (RS-39).
- Comparaciones de secretos en tiempo constante (`CryptographicOperations.FixedTimeEquals`).
- Valores de seguridad (tiempos, límites, iteraciones) desde la configuración validada al arrancar (RNF-13), no como literales sueltos.
- Errores al usuario como `ProblemDetails`, sin trazas ni detalles internos (RS-56).
