// Hora local del navegador y reintento del step-up (T18, RNF-01, RS-53).
// La API guarda la hora en UTC. El servidor no conoce la zona del navegador.
function cryptolabLocalTimes() {
    document.querySelectorAll('time[datetime]').forEach(function (element) {
        var date = new Date(element.dateTime);
        if (Number.isNaN(date.getTime())) {
            return;
        }

        element.textContent = new Intl.DateTimeFormat('es', {
            dateStyle: 'short',
            timeStyle: 'medium'
        }).format(date);
    });
}

// El formulario con este id solo lo pinta el servidor si el callback de step-up
// dejó la marca de un solo uso. Un GET a /transfers/continue, sin esa marca, no
// tiene este formulario y no se envía (RF-27). Un GET no llevaría el antiforgery.
function cryptolabResumeTransfer() {
    var form = document.getElementById('resume-transfer');
    if (!form || form.getAttribute('data-submitted') === '1') {
        return;
    }

    form.setAttribute('data-submitted', '1');
    form.submit();
}

function cryptolabEnhance() {
    cryptolabLocalTimes();
    cryptolabResumeTransfer();
}

cryptolabEnhance();

// Blazor emite enhancedload en su propio objeto, no en document: escuchado en document
// nunca llegaba, y el historial abierto desde el menú (navegación mejorada) se quedaba
// en UTC (T18d). Este script va después de blazor.web.js, así que Blazor ya existe.
if (window.Blazor && typeof window.Blazor.addEventListener === 'function') {
    window.Blazor.addEventListener('enhancedload', cryptolabEnhance);
}
