---
name: implement-task
description: Procedimiento para implementar una tarea del plan de CryptoLab (T01 a T20 de docs/implementation-plan.md) en su rama local, con sus casos negativos como pruebas. Úsala cuando el humano pida trabajar una tarea, por ejemplo "implementa T05".
---

# Implementar una tarea del plan

Una sola tarea por sesión. Las reglas generales están en `AGENTS.md`; aquí está el orden de trabajo.

## 1. Prepara

1. Lee la sección de la tarea en `docs/implementation-plan.md` y **solo** lo que indica su línea "Leer:".
2. Comprueba que las tareas de "Depende de" ya estén en `main`. Si falta alguna, detente y avisa.
3. Crea la rama local `task/Tnn-<nombre-corto>` desde `main`.

## 2. Resuelve lo "por verificar"

Si la tarea tiene puntos "Por verificar", compruébalos primero (en el código fuente de la dependencia, su documentación oficial o una prueba mínima). Anota el resultado y la fuente. Si alguno contradice un requisito o el contrato, **detente y consulta al humano** antes de seguir.

## 3. Pruebas primero

Escribe una prueba por cada caso ❌ de la tarea, en `tests/CryptoLab.Tests` (xUnit) o `tests/e2e` (Playwright), con el comentario del ataque que simula. Los casos marcados *(Si)* van al final, solo si da el tiempo.

## 4. Implementa

Implementa lo que dice "Qué hace", siguiendo el contrato (`openapi.yaml`, `docs/oidc-client-registration.md`) y las reglas para el código de `AGENTS.md`. Solo dependencias aprobadas.

## 5. Comprueba

Ejecuta `dotnet build`, `dotnet test` y, si la tarea tiene E2E, `npx playwright test` en `tests/e2e`. Guarda la salida real.

## 6. Reporta y detente

Haz los commits en la rama (el hook de Gitleaks debe pasar) y reporta al humano:

- qué se hizo y qué archivos cambió;
- cada caso ❌ con su prueba y su resultado real;
- los puntos "por verificar" con su resultado y su fuente;
- lo que quedó pendiente o falló.

No hagas merge ni push, y no empieces otra tarea.
