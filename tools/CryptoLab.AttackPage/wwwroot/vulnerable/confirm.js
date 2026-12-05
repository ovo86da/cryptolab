// Pantalla simulada (T19): el clic solo cambia el texto. Sin fetch ni formulario: no hay
// dinero ni servidor detrás.
const button = document.getElementById('fake-confirm');
const result = document.getElementById('fake-result');

button.addEventListener('click', () => {
  result.textContent = 'Transferencia enviada (simulada)';
  button.disabled = true;
});
