---
paths: ['tests/CryptoLab.Tests/**']
---

# Pruebas xUnit

- Nombre: `Metodo_Condicion_Resultado` en inglés; el comentario de la prueba negativa, en español, dice qué ataque simula y cuál caso ❌ cubre (por ejemplo, `// US-19 ❌6`).
- Sin `Thread.Sleep` ni esperas reales: el reloj se controla con una subclase propia de `TimeProvider`.
- Cada prueba usa sus propios datos; ninguna depende del orden ni del estado que deja otra.
- Las pruebas de concurrencia lanzan las peticiones en paralelo de verdad y comprueban el estado final en la base.
- Nunca se debilita una aserción para que la prueba pase.
