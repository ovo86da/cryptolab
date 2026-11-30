# Prompt 03: decisiones de diseño, contratos y plan de tareas (paso 5)

Mensaje del instructor al agente en Claude Code, el 30 de noviembre de 2026, guardado tal cual como registro del paso 5. No hubo un prompt aparte: este mensaje es el pedido.

---

Es una POC para una clase: no me hagas más preguntas de diseño. Decide tú cada
pregunta abierta (6 a 12, 14, 15, 17 a 19) con la opción más simple que cumpla
los requisitos aprobados y se vea bien en la demostración, y sigue.

Solo detente y pregúntame si:
- necesitas una dependencia nueva;
- hay que cambiar un requisito o una historia aprobados, o ampliar el alcance;
- la decisión cambia lo que se muestra en la demostración de clase.

Pautas:
- Monto (10): entero en centavos, como ya dice la bitácora.
- Reautenticación (12): el mecanismo más simple que cumpla RS-14 y RS-18 y
  pase US-19 ❌10. Prefiere claims estándar (auth_time, acr, sub) antes que
  algo a medida, y explícalo en un párrafo.
- Lo que no puedas verificar, márcalo "por verificar" y que lo resuelva la
  tarea de implementación correspondiente.
- El pendiente de revisar el ADR 0001 contra los requisitos ya se hizo:
  márcalo como hecho.

Sin prompt 03 aparte: guarda este mensaje como prompts/03-design-contracts.md,
como registro del paso.

Entrega en un solo commit local: openapi.yaml, el registro del cliente OIDC
(RS-58), docs/implementation-plan.md (tareas en orden, con prioridad,
requisitos y casos ❌ que cubre cada una) y las respuestas en la sección de
preguntas abiertas de requirements.md. Al final dame solo una tabla con cada
decisión tomada (pregunta, decisión, motivo en una línea). No pongas la
etiqueta stage-02-design ni toques el plan maestro ni la bitácora: eso lo
hago yo después de revisar.
