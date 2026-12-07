---
name: threat-model
description: Elabora o actualiza el threat model de CryptoLab con STRIDE (docs/threat-model.md y docs/abuse-cases.md) a partir de los requisitos, los ADR y la POC. Úsala cuando el instructor pida el threat model, o cuando un ADR nuevo cambie componentes, flujos o límites de confianza.
---

# Threat model de CryptoLab

Procedimiento para el paso 4 del plan maestro: threat model con STRIDE y casos de abuso. Lo ejecuta el agente principal, conversando con el instructor. Después lo revisa el subagente `threat-model-reviewer`, y lo aprueba el instructor.

## Antes de empezar, lee

1. `docs/requirements.md`: los requisitos de seguridad (RS), sus prioridades y las limitaciones documentadas.
2. `docs/user-stories.md`: los casos negativos (❌), que son las pruebas existentes.
3. `docs/adr/`: todos los ADR aceptados o propuestos.
4. `docs/poc/0001-passkeys-openiddict.md`: sobre todo "Sorpresas" y "Cambios propuestos".
5. `docs/decision-log.md`: las decisiones y las "Reglas para el código".
6. `CRYPTOLAB-MASTER-PLAN.md`, §6 (flujo) y §12 (validación).

No preguntes lo que ya está en esos documentos.

## Qué produces

- `docs/threat-model.md`: el diagrama de flujo de datos, los límites de confianza y la tabla STRIDE.
- `docs/abuse-cases.md`: los casos de abuso, escritos desde el atacante.
- Una sección "Cambios propuestos" al final de `docs/threat-model.md` con los requisitos o las pruebas que faltan. No edites los documentos aprobados.

## Procedimiento

### 1. Inventario

Lista los componentes, los almacenes de datos y los actores a partir de los documentos. Como punto de partida, comprueba al menos estos:

- **Actores:** cliente legítimo, atacante externo, atacante con una sesión robada, operador (instructor).
- **Componentes:** navegador, web Blazor (BFF), servidor de identidad (OpenIddict con ASP.NET Core Identity), API de cuentas y transferencias, herramienta local de administración (comando del instructor, rotación y generación de claves).
- **Almacenes:** base SQLite del servidor de identidad, base SQLite de la API, archivos `.key` (clave maestra y pepper). Ningún componente envía correo: no hay buzón.
- **Externos:** el autenticador (Touch ID con iCloud Keychain, autenticador virtual en las pruebas).

Si el inventario no coincide con los ADR, detente y pregunta.

### 2. Flujos y límites de confianza

Dibuja un diagrama Mermaid (`flowchart`) con un `subgraph` por zona de confianza. Numera cada límite (`L1`, `L2`…) y describe en una tabla qué cruza: datos, credenciales y protocolo. Como mínimo:

- navegador → web;
- navegador → servidor de identidad (páginas de inicio de sesión y WebAuthn);
- web → servidor de identidad (OIDC: token, renovación y revocación);
- web → API (access token JWT);
- servidor de identidad y API → sus bases;
- aplicaciones → archivos `.key`;
- operador → herramienta local.

### 3. STRIDE por límite

Recorre cada límite y cada almacén con las seis categorías, con los nombres de la presentación:

| Amenaza | Propiedad que viola |
|---|---|
| Suplantación | Autenticación |
| Manipulación | Integridad |
| Repudio | No repudio |
| Divulgación | Confidencialidad |
| Denegación de servicio | Disponibilidad |
| Elevación de privilegios | Autorización |

No todas aplican a todos los límites. Si una categoría no aplica, dilo en una línea, con la razón.

Cada amenaza va en una fila con estas columnas:

| Id | Límite o almacén | STRIDE | Amenaza concreta en CryptoLab | Control (RS o RF) | Prueba (historia y caso ❌) | Prioridad del control | Estado |
|---|---|---|---|---|---|---|---|

- **Amenaza concreta:** qué hace el atacante en esta aplicación, no la definición de la categoría. Por ejemplo, "una página en otro puerto de `localhost` pide una passkey y la envía al servidor de identidad", no "suplantación del origen".
- **Control:** el requisito que ya la cubre, con su id. Comprueba que el requisito exista y diga eso.
- **Prueba:** la historia y el caso negativo que la verifican. Si no hay, déjalo vacío: es un hueco.
- **Estado:**
  - **Cubierta:** tiene control y prueba;
  - **Hueco:** falta el control o la prueba;
  - **Riesgo aceptado:** el instructor decidió no cubrirla, con su motivo;
  - **Fuera de alcance:** ya está en "Fuera de alcance" o en las limitaciones documentadas.

### 4. Coherencia de prioridades

Marca como hueco toda amenaza cuyo control sea "Si da el tiempo" o "Solo documentado" pero proteja un flujo "Imprescindible". Por ejemplo, un control que solo existe en la auditoría completa, cuando el flujo se muestra en la demostración.

### 5. Casos de abuso

En `docs/abuse-cases.md`, un caso por cada amenaza que se pueda demostrar o probar:

```markdown
### AC-01: <título corto>

- **Atacante y punto de partida:** qué tiene (una sesión robada, la base sin el pepper, una página en otro origin…).
- **Pasos:** lo que intenta, en orden.
- **Qué debe pasar:** la defensa y lo que ve el atacante.
- **Requisitos:** RS-xx.
- **Prueba:** US-xx, caso ❌.
- **En la demostración:** sí o no.
```

### 6. Decisiones del instructor

Junta todos los huecos en una sola lista y preséntalos de una vez, no uno por uno. Para cada hueco, propone una opción y explica por qué:

- agregar un requisito, con su prioridad;
- agregar solo una prueba;
- aceptar el riesgo, con el motivo;
- documentarlo como limitación.

Pregunta solo lo que necesita una decisión del instructor. Si la opción simple y correcta es evidente, aplícala y anótala como supuesto.

### 7. Revisión independiente

Cuando el borrador esté completo, pide la revisión al subagente `threat-model-reviewer`. Por ejemplo: "Usa el subagente threat-model-reviewer para revisar docs/threat-model.md y docs/abuse-cases.md". Incorpora sus hallazgos o explica por qué no los incorporas. Muestra al instructor el resumen y los hallazgos, y espera su aprobación.

## Reglas

- **Cada amenaza aceptada se convierte en un requisito de seguridad y en al menos una prueba negativa.** Es la regla de la diapositiva de STRIDE.
- **No agregues alcance sin preguntar.** Una amenaza nueva puede terminar como limitación documentada, no siempre como código.
- **No inventes.** Si una afirmación sobre Identity, OpenIddict o el navegador no está en los documentos ni en una fuente oficial, márcala como "por verificar".
- **No edites documentos aprobados:** los requisitos, los ADR, la bitácora y el plan maestro. Los cambios van en "Cambios propuestos".
- **El threat model es de la aplicación.** Los riesgos de los agentes de IA y del MCP van en `docs/agent-security.md`, no aquí.
- **Sin secretos:** ningún ejemplo lleva contraseñas, semillas, tokens ni claves reales.
- **Idioma:** documentación en español; identificadores técnicos en inglés.
