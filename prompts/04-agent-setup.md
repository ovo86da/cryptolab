# Paso 6: configurar los agentes

Prompt que el instructor le dio al agente para el paso 6 del recorrido. Se guarda como registro del paso.

```text
Antes de seguir: convierte stage-00-initial y stage-02-design en etiquetas
anotadas, sobre los mismos commits, con un mensaje corto de qué cierra cada
etapa. De aquí en adelante, todas las etiquetas son anotadas.

Paso 6, configurar los agentes, con alcance mínimo: solo lo que hace falta
para implementar las tareas T01 a T20. Requisito central: el repositorio
funciona igual abierto en Claude Code o en Cursor, sin depender del otro.

1. AGENTS.md, de menos de 150 líneas: las "Reglas para el código" de la
   bitácora, el idioma, las reglas del proceso (no agregar dependencias ni
   cambiar requisitos sin aprobación, no inventar resultados de pruebas, una
   tarea por sesión, leer solo lo que indica la línea "Leer:" de la tarea) y
   punteros a los documentos, sin copiar su contenido.
2. CLAUDE.md que solo importa AGENTS.md (@AGENTS.md), para que Claude Code y
   Cursor lean la misma fuente.
3. Subagentes por rol (plan maestro §7) y skills: una sola fuente en
   .claude/, como ya hicimos con threat-model. Los de solo lectura llevan
   `tools` (Claude Code) y `readonly: true` (Cursor).
4. Rules: .claude/rules/ y .cursor/rules/*.mdc, cortas, con el mismo
   contenido y sin duplicar AGENTS.md.
5. Hooks: solo hooks de Git, que valen para los dos clientes. Pre-commit con
   Gitleaks, bloqueante. Si necesita una imagen de Docker o una herramienta
   nueva, propónmela con versión y digest antes de usarla.
6. README, sección "Usar con Claude Code o Cursor": qué lee cada cliente, el
   ajuste de Cursor "Include third-party Plugins, Skills, and other configs",
   cómo activar los hooks de Git y cómo comprobar en cada cliente que
   aparecen los subagentes, las skills y las rules.
7. Verifica cada punto contra la documentación oficial de los dos clientes.
   Lo que no puedas confirmar, márcalo "por verificar" y yo lo pruebo
   abriendo el repositorio en cada uno.
8. Fuera de este paso, para sus propias POC: MCP, Semgrep en post-commit y
   el triage con un modelo local.

Decide tú el resto con la opción más simple. Al final, una tabla con las
decisiones y otra con lo que quedó "por verificar" en cada cliente, un commit
local y la etiqueta anotada stage-03-agent-setup. No toques el plan maestro
ni la bitácora.
```
