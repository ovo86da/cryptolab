// Comprueba el sitio de documentación para los estudiantes (docs/site, D01 a D03) como lo
// abre un estudiante: con file://, sin servidor y sin internet.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { expect, test as base } from '@playwright/test';
import { repo } from '../support/lab';

const file = path.join(repo, 'docs', 'site', 'index.html');
const site = pathToFileURL(file).href;

// En cada prueba: sin red, ninguna petición fuera de file: y ningún error de consola.
const test = base.extend<{ isolated: void }>({
  isolated: [
    async ({ page, context }, use) => {
      const problems: string[] = [];
      await context.setOffline(true);
      page.on('request', (request) => {
        if (!/^(file|data):/.test(request.url())) {
          problems.push(`petición externa: ${request.url()}`);
        }
      });
      page.on('requestfailed', (request) => problems.push(`no cargó: ${request.url()}`));
      page.on('console', (message) => {
        if (message.type() === 'error') {
          problems.push(`consola: ${message.text()}`);
        }
      });
      page.on('pageerror', (error) => problems.push(`excepción: ${error.message}`));
      await page.goto(site);
      await use();
      expect(problems).toEqual([]);
    },
    { auto: true },
  ],
});

test('cada sección está en el índice y se abre sola', async ({ page }) => {
  const sections = await page.locator('main > section').evaluateAll((nodes) =>
    nodes.map((node) => ({ id: node.id, title: node.querySelector('h1')!.textContent! })));
  expect(sections.length).toBeGreaterThan(0);
  for (const { id, title } of sections) {
    await page.locator('#toc').getByRole('link', { name: title, exact: true }).click();
    await expect(page.locator('main > section:visible')).toHaveCount(1);
    await expect(page.locator(`main > section#${id}`)).toBeVisible();
    await expect(page.locator('#toc a[aria-current]')).toHaveText(title);
  }
});

test('los enlaces internos y los archivos enlazados existen, sin ids repetidos', async ({ page }) => {
  const { ids, links } = await page.evaluate(() => ({
    ids: [...document.querySelectorAll('[id]')].map((node) => node.id),
    links: [...document.querySelectorAll('a[href], img[src], script[src], link[href]')]
      .map((node) => node.getAttribute('href') ?? node.getAttribute('src')!),
  }));
  expect(ids.filter((id, index) => ids.indexOf(id) !== index)).toEqual([]);
  const broken = links.filter((link) => {
    if (link.startsWith('#')) {
      return !ids.includes(link.slice(1));
    }
    if (/^(https?|data):/.test(link)) {
      return false;
    }
    const target = fileURLToPath(new URL(link, site));
    // Un enlace que sale del repositorio solo funcionaría en la máquina de quien lo escribió.
    return !target.startsWith(repo + path.sep) || !existsSync(target);
  });
  expect(broken).toEqual([]);
});

test('todas las imágenes cargan y tienen texto alternativo', async ({ page }) => {
  // Las secciones ocultas también cuentan: se muestran todas.
  await page.evaluate(() => document.documentElement.classList.remove('js'));
  const broken = await page.locator('main img').evaluateAll(async (nodes) => {
    const bad: string[] = [];
    for (const node of nodes as HTMLImageElement[]) {
      await node.decode().catch(() => undefined);
      if (node.naturalWidth === 0 || node.alt.trim() === '') {
        bad.push(node.getAttribute('src')!);
      }
    }
    return bad;
  });
  expect(broken).toEqual([]);
});

test('el buscador encuentra cada sección, sin tildes, y trata lo escrito como texto', async ({ page }) => {
  const search = page.getByRole('searchbox');
  const titles = await page.locator('main > section > h1').allTextContents();
  for (const title of titles) {
    await search.fill(title.normalize('NFD').replace(/[̀-ͯ]/g, '').toUpperCase());
    await expect(page.locator('#results a').filter({ hasText: title }).first()).toBeVisible();
  }

  // Un término del cuerpo lleva a su apartado con el teclado.
  await search.fill('git worktree remove');
  await search.press('Enter');
  await expect(page.locator('#stages')).toBeVisible();
  await expect(page.locator('#results')).toBeHidden();

  // XSS por el DOM: si el buscador usara innerHTML, esto crearía una imagen y correría el script.
  await search.fill('<img src=x onerror=alert(1)>');
  await expect(page.locator('#results')).toContainText('Sin resultados');
  await expect(page.locator('#results img')).toHaveCount(0);
});

test('el tema sigue al sistema, cambia con el botón y se recuerda', async ({ page }) => {
  const html = page.locator('html');
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(html).toHaveAttribute('data-theme', 'dark');
  await page.getByRole('button', { name: 'Modo claro' }).click();
  await expect(html).toHaveAttribute('data-theme', 'light');
  await page.reload();
  await expect(html).toHaveAttribute('data-theme', 'light');
});

test('copiar entrega el comando exacto', async ({ page, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await page.goto(`${site}#start-up`);
  const box = page.locator('#start .code').filter({ hasText: '-- up' });
  await box.getByRole('button').click();
  await expect(box.getByRole('button')).toHaveText('Copiado');
  expect(await page.evaluate(() => navigator.clipboard.readText()))
    .toBe('dotnet run --project tools/CryptoLab.Tool -- up');
});

test('todos los bloques de código tienen color, y su texto no cambia', async ({ page, browser }) => {
  const read = (nodes: Element[]) => nodes.map((node) => node.textContent);
  const painted = page.locator('pre > code');
  expect(await painted.evaluateAll((nodes) =>
    nodes.filter((node) => !node.querySelector('[class^="t-"]')).map((node) => node.textContent))).toEqual([]);
  // Sin JavaScript nadie colorea: ese es el texto original.
  const context = await browser.newContext({ javaScriptEnabled: false });
  const plain = await context.newPage();
  await plain.goto(site);
  const original = await plain.locator('pre > code').allTextContents();
  expect(await painted.evaluateAll(read)).toEqual(original);
  await context.close();
});

test('sin JavaScript se lee el documento entero', async ({ browser }) => {
  const context = await browser.newContext({ javaScriptEnabled: false, offline: true });
  const page = await context.newPage();
  await page.goto(site);
  const total = await page.locator('main > section').count();
  await expect(page.locator('main > section:visible')).toHaveCount(total);
  await context.close();
});

test('en una pantalla angosta nada desborda y el índice se abre con su botón', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 800 });
  for (const id of await page.locator('main > section').evaluateAll((nodes) => nodes.map((node) => node.id))) {
    await page.goto(`${site}#${id}`);
    const extra = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    expect(extra, `desborde en ${id}`).toBeLessThanOrEqual(0);
  }
  // La lista de resultados también tiene que caber: es más ancha que el campo.
  await page.getByRole('searchbox').fill('passkey');
  const box = (await page.locator('#results').boundingBox())!;
  expect(box.x).toBeGreaterThanOrEqual(0);
  expect(box.x + box.width).toBeLessThanOrEqual(390);
  await page.getByRole('searchbox').press('Escape');
  await page.getByRole('button', { name: 'Índice' }).click();
  await expect(page.locator('#toc')).toBeVisible();
});

test('cada componente de la arquitectura se recorre con el teclado', async ({ page }) => {
  await page.goto(`${site}#architecture`);
  const order = ['browser', 'web', 'identity', 'api', 'idpdb', 'apidb', 'keys', 'tool', 'attack'];
  const radios = page.locator('#architecture-picker [role="radio"]');
  await expect(radios).toHaveCount(order.length);
  await radios.first().focus();
  for (let index = 0; index < order.length; index++) {
    if (index > 0) {
      await page.keyboard.press('ArrowRight');
    }
    const id = order[index];
    await expect(radios.nth(index)).toBeFocused();
    await expect(radios.nth(index)).toHaveAttribute('aria-checked', 'true');
    const article = page.locator(`#architecture-detail article[data-node="${id}"]`);
    await expect(article).toBeVisible();
    await expect(article).toContainText('Función');
    await expect(article).toContainText('Conexiones');
    await expect(page.locator(`.arch-wide [data-node="${id}"]`)).toHaveClass(/is-on/);
  }
});

test('las cajas del diagrama de arquitectura responden al clic', async ({ page }) => {
  for (const [width, svg] of [[1280, '.arch-wide'], [390, '.arch-narrow']] as const) {
    await page.setViewportSize({ width, height: 900 });
    await page.goto(`${site}#architecture`);
    const ids = await page.locator(`${svg} .node`).evaluateAll((nodes) => nodes.map((node) => node.getAttribute('data-node')!));
    expect(ids).toHaveLength(9);
    for (const id of ids) {
      await page.locator(`${svg} [data-node="${id}"]`).click();
      await expect(page.locator('#architecture-detail article:visible')).toHaveAttribute('data-node', id);
      await expect(page.locator(`#architecture-picker [data-node="${id}"]`)).toHaveAttribute('aria-checked', 'true');
    }
  }
});

// Una flecha que termina en otra caja enseña un flujo que no existe. Se comprueba la
// geometría: cada extremo toca el borde de la caja que nombra y el trazo no cruza otras.
for (const [section, svg] of [['architecture', '.arch-wide'], ['threats', '.dfd']] as const) {
  test(`las flechas de ${svg} unen las cajas que dicen unir`, async ({ page }) => {
    await page.goto(`${site}#${section}`);
    const wrong = await page.locator(svg).evaluate((root) => {
      const boxes = new Map([...root.querySelectorAll('[data-node]')].map((node) =>
        [node.getAttribute('data-node')!, (node.querySelector('.card') as SVGRectElement).getBBox()]));
      const inside = (box: DOMRect, point: DOMPoint, margin: number): boolean =>
        point.x > box.x - margin && point.x < box.x + box.width + margin
        && point.y > box.y - margin && point.y < box.y + box.height + margin;
      const touches = (box: DOMRect | undefined, point: DOMPoint): boolean =>
        box !== undefined && inside(box, point, 1) && !inside(box, point, -1);
      const bad: string[] = [];
      for (const edge of root.querySelectorAll<SVGPathElement>('.edge')) {
        const [a, b] = [edge.dataset.a!, edge.dataset.b!];
        const length = edge.getTotalLength();
        if (!touches(boxes.get(a), edge.getPointAtLength(0))) { bad.push(`${a} → ${b}: no sale de ${a}`); }
        if (!touches(boxes.get(b), edge.getPointAtLength(length))) { bad.push(`${a} → ${b}: no llega a ${b}`); }
        for (const [id, box] of boxes) {
          for (let at = 0; at <= length; at += 2) {
            if (inside(box, edge.getPointAtLength(at), -2)) { bad.push(`${a} → ${b}: atraviesa ${id}`); break; }
          }
        }
      }
      return bad;
    });
    expect(wrong).toEqual([]);
  });
}

test('el flujo de datos tiene los límites del threat model, en su dirección', async ({ page }) => {
  // threat-model.md, secciones 2 y 3. L6 y L8 unen varios almacenes; L7 y L11 no existen.
  const expected: Record<string, string> = {
    L1: 'browser>web', L2: 'browser>identity', L3: 'web>identity', L4: 'web>api', L5: 'api>identity',
    L9: 'browser>authenticator', L10: 'client>api', L12: 'attack>identity',
  };
  const edges = await page.locator('.dfd .edge').evaluateAll((nodes) =>
    (nodes as SVGPathElement[]).map((node) => [node.dataset.limit!, `${node.dataset.a}>${node.dataset.b}`]));
  for (const [limit, route] of Object.entries(expected)) {
    expect(edges.filter(([id]) => id === limit).map(([, found]) => found), limit).toEqual([route]);
  }
  const rows = await page.locator('#threats-dfd ~ .table').first().locator('tbody td:first-child').allTextContents();
  expect([...new Set(edges.map(([id]) => id).filter((id) => id !== '—'))].sort()).toEqual([...rows].sort());
});

test('cada flujo se recorre de principio a fin con el teclado', async ({ page }) => {
  const flows = ['flow-passkey', 'flow-totp', 'flow-activate', 'flow-register', 'flow-transfer', 'flow-logout'];
  for (const id of flows) {
    await page.goto(`${site}#${id}`);
    const buttons = page.locator(`h2#${id} + .flow ol button`);
    const count = await buttons.count();
    expect(count, id).toBeGreaterThan(4);
    await buttons.first().focus();
    for (let index = 0; index < count; index++) {
      if (index > 0) {
        await page.keyboard.press('ArrowDown');
      }
      await expect(buttons.nth(index)).toBeFocused();
      await expect(buttons.nth(index)).toHaveAttribute('aria-current', 'step');
      const why = buttons.nth(index).locator('xpath=following-sibling::p[1]');
      expect((await why.innerText()).trim().length).toBeGreaterThan(20);
      // La fila resaltada del diagrama une los mismos participantes que el texto del paso.
      const route = (await buttons.nth(index).locator('.route').innerText()).split(' → ');
      const row = page.locator(`h2#${id} + .flow .seq .row.on`);
      await expect(row.locator('.number')).toHaveText(String(index + 1));
      const hops = await row.locator('.hop').evaluateAll((nodes) => (nodes as SVGGElement[]).map((node) => {
        const line = node.querySelector<SVGPathElement>('.line')!;
        const head = (name: string): number => {
          const box = node.ownerSVGElement!.querySelector<SVGRectElement>(`[data-actor="${name}"] rect`)!.getBBox();
          return box.x + box.width / 2;
        };
        // Cada extremo cae sobre la columna de quien dice el paso.
        const touches = Math.abs(line.getPointAtLength(0).x - head(node.dataset.from!)) < 3
          && Math.abs(line.getPointAtLength(line.getTotalLength()).x - head(node.dataset.to!)) < 3;
        return `${node.dataset.from}>${node.dataset.to}:${touches}`;
      }));
      expect(hops).toEqual(route.length === 1
        ? [`${route[0]}>${route[0]}:true`]
        : route.slice(1).map((to, at) => `${route[at]}>${to}:true`));
      // Ninguna flecha queda sin decir qué lleva.
      const messages = await row.locator('.msg').allTextContents();
      expect(messages.filter((text) => text.trim() !== '')).toHaveLength(hops.length);
      // La fila y su explicación quedan a la vez en pantalla, sin que el panel tape la fila.
      await expect(why).toBeInViewport({ ratio: 1 });
      await expect.poll(async () => {
        const band = (await page.locator(`h2#${id} + .flow .band.on`).boundingBox())!;
        const dock = (await page.locator(`h2#${id} + .flow .seq-dock`).boundingBox())!;
        const names = (await page.locator(`h2#${id} + .flow .seq-head`).boundingBox())!;
        return names.y >= 55 && band.y >= names.y + names.height - 2 && band.y + band.height <= dock.y + 1;
      }, { message: `${id}, paso ${index + 1}` }).toBe(true);
    }
    await expect(buttons.last()).toHaveAttribute('aria-current', 'step');
  }
});

test('un flujo se reproduce, se pausa y responde al clic en sus filas', async ({ page }) => {
  await page.clock.install();
  await page.goto(`${site}#flow-transfer`);
  const flow = page.locator('h2#flow-transfer + .flow');
  const status = flow.getByRole('status');
  await flow.getByRole('button', { name: 'Reproducir' }).click();
  await expect(status).toHaveText('Paso 1 de 8');
  await page.clock.runFor(6100);
  await expect(status).toHaveText('Paso 2 de 8');
  await flow.getByRole('button', { name: 'Pausar' }).click();
  await page.clock.runFor(20000);
  await expect(status).toHaveText('Paso 2 de 8');
  await flow.locator('.seq .row').nth(3).click();
  await expect(status).toHaveText('Paso 4 de 8');
  await expect(flow.locator('li:visible')).toHaveCount(1);
  await expect(flow.locator('li:visible')).toContainText('401 y el desafío');
  await flow.getByRole('button', { name: 'Siguiente' }).click();
  await expect(status).toHaveText('Paso 5 de 8');
  await flow.getByRole('button', { name: 'Ver todo el texto' }).click();
  await expect(flow.locator('li:visible')).toHaveCount(8);
});

test('en un monitor grande el texto va centrado y los diagramas usan más ancho', async ({ page }) => {
  for (const width of [1360, 1920, 2560]) {
    await page.setViewportSize({ width, height: 1080 });
    await page.goto(`${site}#flows`);
    const area = (await page.locator('main').boundingBox())!;
    const text = (await page.locator('#flows > p.lead').boundingBox())!;
    const flow = (await page.locator('#flows > .flow').first().boundingBox())!;
    for (const box of [text, flow]) {
      const left = box.x - area.x;
      const right = area.x + area.width - box.x - box.width;
      expect(Math.abs(left - right), `centrado a ${width}`).toBeLessThanOrEqual(2);
    }
    expect(flow.width, `diagrama a ${width}`).toBeGreaterThan(text.width * 1.15);
  }
});

test('la auditoría del sitio nombra los eventos, causas y acciones que declara el código', async ({ page }) => {
  // Los textos fijos salen de las constantes de las dos clases que escriben la auditoría.
  const identity = readFileSync(path.join(repo, 'src/CryptoLab.Identity/SecurityAudit.cs'), 'utf8');
  const api = readFileSync(path.join(repo, 'src/CryptoLab.Api/TransferAudit.cs'), 'utf8');
  const declared = [...`${identity}\n${api}`.matchAll(/public const string (\w+) = "([^"]+)"/g)]
    .filter(([, name]) => !name.endsWith('Item')).map(([, , value]) => value);
  expect(declared.length).toBeGreaterThan(30);
  await page.goto(`${site}#audit`);
  const shown = new Set(await page.locator('#audit :is(code, .pill)').allTextContents());
  expect([...new Set(declared)].filter((value) => !shown.has(value))).toEqual([]);
  // Las plantillas del log son las mismas, con los huecos en el mismo orden.
  for (const source of [identity, api]) {
    const template = /"(Auditoría \{[^"]+)"/.exec(source)![1];
    expect(shown.has(template), template).toBe(true);
  }
});

test('cada zona del diagrama tiene su explicación, con el mismo nivel de confianza', async ({ page }) => {
  await page.goto(`${site}#threats`);
  const drawn = await page.locator('.dfd .ztag').allTextContents();
  const cards = page.locator('.zones [data-zone]');
  const zones = await cards.evaluateAll((nodes) => nodes.map((node) => node.getAttribute('data-zone')!));
  // Las zonas son las que declara el threat model, sin otras y sin que falte una.
  const model = readFileSync(path.join(repo, 'docs/threat-model.md'), 'utf8');
  expect(zones).toEqual([...model.matchAll(/subgraph (Z\d+)\[/g)].map(([, id]) => id));
  expect([...new Set(drawn.map((text) => text.split(' · ')[0]))].sort()).toEqual([...zones].sort());
  for (const text of drawn) {
    const [id, trust] = text.split(' · ');
    const card = page.locator(`.zones [data-zone="${id}"]`);
    expect((await card.locator('.pill').innerText()).toLowerCase()).toBe(trust.toLowerCase());
    await expect(card).toContainText('Por qué.');
  }
});

test('los títulos se distinguen por color en los dos temas', async ({ page }) => {
  for (const colorScheme of ['light', 'dark'] as const) {
    await page.emulateMedia({ colorScheme });
    await page.goto(`${site}#practice`);
    const colors = await page.locator('#practice').evaluate((section) =>
      ['h1', 'h2', 'h3', 'p > .topic'].map((selector) => getComputedStyle(section.querySelector(selector)!).color));
    expect(new Set(colors).size, colorScheme).toBe(4);
  }
});

test('cada prueba de seguridad que cita el sitio existe, y los totales son los del plan de pruebas', async ({ page }) => {
  const cited = await page.locator('.attacks .test-name').evaluateAll((nodes) =>
    nodes.map((node) => ({ file: node.getAttribute('data-file')!, name: node.textContent! })));
  expect(cited.length).toBeGreaterThan(0);
  for (const { file: source, name } of cited) {
    const code = readFileSync(path.join(repo, 'tests/CryptoLab.Tests', source), 'utf8');
    expect(code, `${source} · ${name}`).toMatch(new RegExp(`(Task|void) ${name}\\(`));
  }
  const plan = readFileSync(path.join(repo, 'docs/test-plan.md'), 'utf8');
  const count = (row: RegExp) => plan.match(row)![1];
  await expect(page.locator('#testing')).toContainText(
    `De ${count(/Total de casos[^|]*\| \*\*(\d+)/)} casos, ${count(/\| Cubierto \| (\d+) \|/)} tienen prueba, ` +
    `${count(/\| Si da el tiempo[^|]*\| (\d+) \|/)} quedaron para tareas que no se hicieron en v1.0.0 y ${count(/\| No aplica[^|]*\| (\d+) \|/)} ya no aplican.`);
});

test('sin rutas personales, y Mailpit solo en "Recorrer las etapas"', async ({ page }) => {
  const source = readFileSync(file, 'utf8');
  expect(source).not.toMatch(/\/Users\/|~\/Documents|fuente-app/);
  const mentions = await page.locator('main > section').evaluateAll((nodes) =>
    nodes.filter((node) => /mailpit/i.test(node.textContent!)).map((node) => node.id));
  expect(mentions).toEqual(['stages']);
});

test('el índice tiene las 16 secciones en el orden del plan', async ({ page }) => {
  const ids = await page.locator('main > section').evaluateAll((nodes) => nodes.map((node) => node.id));
  expect(ids).toEqual([
    'home', 'start', 'stages', 'architecture', 'data', 'keys', 'audit', 'flows',
    'practice', 'testing', 'threats', 'decisions', 'ai-process', 'glossary',
    'troubleshooting', 'references',
  ]);
});

test('cada ejercicio cita un requisito que existe', async () => {
  const html = readFileSync(file, 'utf8');
  const requirements = readFileSync(path.join(repo, 'docs', 'requirements.md'), 'utf8');
  const cited = [...html.matchAll(/data-req="([^"]+)"/g)].flatMap((match) => match[1].split(/\s+/));
  expect(cited.length).toBeGreaterThan(15);
  expect(cited.filter((id) => !requirements.includes(`| ${id} |`))).toEqual([]);
});

test('las versiones son las que fija el repositorio', async ({ page }) => {
  const stack = (await page.locator('#home table').first().textContent())!;
  const read = (name: string): string => readFileSync(path.join(repo, name), 'utf8');
  const versions = [
    JSON.parse(read('global.json')).sdk.version as string,
    ...[...read('Directory.Packages.props').matchAll(/<PackageVersion [^>]*Version="([^"]+)"/g)].map((match) => match[1]),
    ...Object.values(JSON.parse(read('tests/e2e/package.json')).devDependencies as Record<string, string>),
    read('.githooks/pre-commit').match(/gitleaks:v([\d.]+)@/)![1],
    read('README.md').match(/semgrep\/semgrep:([\d.]+)@/)![1],
  ];
  expect(versions.length).toBeGreaterThan(10);
  expect(versions.filter((version) => !stack.includes(version))).toEqual([]);
});
