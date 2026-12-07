// Salida de los códigos que se muestran al activar el TOTP. El botón llega al DOM
// después del POST del código, con la navegación mejorada de Blazor, así que el
// listener vive en el documento y no en el botón. Solo sigue una ruta de este sitio:
// el ReturnUrl ya lo normalizó el servidor (US-01 ❌10).

document.addEventListener('change', (event) => {
    const box = event.target;
    if (!(box instanceof HTMLInputElement) || box.id !== 'codes-saved') {
        return;
    }

    const button = document.getElementById('continue-to-bank');
    if (button instanceof HTMLButtonElement) {
        button.disabled = !box.checked;
    }
});

document.addEventListener('click', (event) => {
    const target = event.target;
    if (!(target instanceof Element)) {
        return;
    }

    const button = target.closest('#continue-to-bank');
    if (!(button instanceof HTMLButtonElement) || button.disabled) {
        return;
    }

    const href = button.getAttribute('data-continue-href') ?? '';
    // Una ruta con ":" en la consulta (redirect_uri) sigue siendo de este host.
    // //host y /\host el navegador los manda a otro sitio (T-29).
    if (!href.startsWith('/') || href.startsWith('//') || href.includes('\\')) {
        event.preventDefault();
        return;
    }

    window.location.assign(href);
});
