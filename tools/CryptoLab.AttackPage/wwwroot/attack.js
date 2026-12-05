// Común a las páginas de ataque (T19): marca por cuál de las dos direcciones se abrió la
// página, para mostrar el texto de esa dirección y la franja con el origen.
//
// https://localhost:7199 es el mismo sitio que el banco (el puerto no cuenta para
// SameSite, RFC 6265bis §5.2) y otro origen. http://127.0.0.1:7198 es otro sitio.
// Puertos del plan: oidc-client-registration.md §1.
export const bankOrigin = 'https://localhost:7102';

export const site = location.hostname === 'localhost' ? 'same' : 'cross';

document.body.dataset.site = site;
const label = document.getElementById('attacker-origin');
if (label) {
  label.textContent = site === 'same'
    ? `${location.origin} · mismo sitio que el banco, otro origen`
    : `${location.origin} · otro sitio`;
}

/** Escribe un mensaje con textContent: nada de lo que llega se interpreta como HTML. */
export function show(target, kind, lines) {
  target.replaceChildren();
  const box = document.createElement('div');
  box.className = `notice notice-${kind}`;
  box.setAttribute('role', kind === 'error' ? 'alert' : 'status');
  for (const line of lines) {
    const paragraph = document.createElement('p');
    paragraph.textContent = line;
    box.append(paragraph);
  }
  target.append(box);
}
