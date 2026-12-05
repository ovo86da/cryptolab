// Clickjacking (T19): cada barra cambia la opacidad de su iframe, de 0 (invisible, como
// en el ataque real) a 1, para mostrar en clase qué hay debajo del señuelo. La casilla
// "Mostrar señuelo" lo oculta para ver completa la pantalla enmarcada.
import './attack.js';

for (const slider of document.querySelectorAll('input[type="range"][data-frame]')) {
  const frame = document.getElementById(slider.dataset.frame);
  const output = slider.parentElement.querySelector('output');
  const apply = () => {
    frame.style.opacity = slider.value;
    output.textContent = slider.value;
  };
  slider.addEventListener('input', apply);
  apply();
}

for (const toggle of document.querySelectorAll('input[type="checkbox"][data-bait]')) {
  const bait = document.getElementById(toggle.dataset.bait);
  const apply = () => {
    bait.hidden = !toggle.checked;
  };
  toggle.addEventListener('change', apply);
  apply();
}
