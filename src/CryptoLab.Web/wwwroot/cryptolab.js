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

// Tras el step-up se repite el mismo POST. Un GET no llevaría el antiforgery.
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
document.addEventListener('enhancedload', cryptolabEnhance);
