// CSRF (T19, US-18 ❌11). El formulario apunta a la web; el atacante no tiene el token
// antiforgery ni la clave del resumen, así que pone una clave nueva cualquiera.
// La cuenta de origen es la corriente de ana del seed (DevelopmentSeed): un atacante
// la conocería o la probaría. ?source= la cambia para otra persona.
import { show, site } from './attack.js';

const form = document.getElementById('csrf-form');
const result = document.getElementById('csrf-result');
const source = new URLSearchParams(location.search).get('source');
if (source) {
  form.elements.sourceAccountId.value = source;
}

form.addEventListener('submit', () => {
  form.elements.idempotencyKey.value = crypto.randomUUID();
  // La página no puede leer la respuesta: es de otro origen. Lo que pasó se ve en la
  // pestaña Red de DevTools y en los movimientos del banco.
  show(result, 'info', [
    'Se envió el POST a la web en el iframe oculto.',
    site === 'same'
      ? 'En DevTools → Red, la petición a /transfers lleva la cookie __Host-cryptolab-web y responde 400. En el banco no hay cargo.'
      : 'En DevTools → Red, la petición a /transfers no lleva la cookie __Host-cryptolab-web: la web pide iniciar sesión. En el banco no hay cargo.',
  ]);
});
