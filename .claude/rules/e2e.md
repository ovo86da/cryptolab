---
paths: ['tests/e2e/**']
---

# Pruebas E2E (Playwright, TypeScript)

- Cada prueba usa su propio usuario, para que el acumulado de RF-29 o un bloqueo no afecten a otra (RNF-06).
- Passkeys con el autenticador virtual de Chromium (CDP `WebAuthn.addVirtualAuthenticator`); controla la mediación condicional con `WebAuthn.setAutomaticPresenceSimulation` (POC 0001, sorpresa S6).
- Códigos TOTP con `otpauth`, a partir de la clave en texto de la página; para reusar o avanzar, el código del paso siguiente, sin esperar 30 s.
- Ningún componente envía correo: las pruebas no leen un buzón.
- Locators por rol, etiqueta o texto visible. El healer solo corrige locators, nunca aserciones (S-4).
