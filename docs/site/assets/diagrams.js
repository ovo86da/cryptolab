// Diagramas del sitio (D02): arquitectura y flujos. Script clásico, sin módulos ni fetch,
// porque la página se abre con file://. No usa innerHTML: el texto ya está en el HTML
// y aquí solo cambian clases, aria y textContent (OWASP, DOM based XSS Prevention Cheat Sheet).
(function () {
  'use strict';

  var links = {
    browser: ['web', 'identity'],
    web: ['browser', 'identity', 'api', 'keys'],
    identity: ['browser', 'web', 'api', 'idpdb', 'keys', 'attack'],
    api: ['web', 'identity', 'apidb'],
    idpdb: ['identity'],
    apidb: ['api'],
    keys: ['web', 'identity', 'tool'],
    tool: ['keys'],
    attack: ['web', 'identity']
  };

  function connected(id, other) {
    var list = links[id] || [];
    for (var i = 0; i < list.length; i++) {
      if (list[i] === other) { return true; }
    }
    return false;
  }

  function selectNode(id) {
    var buttons = document.querySelectorAll('#architecture-picker [data-node]');
    for (var i = 0; i < buttons.length; i++) {
      var on = buttons[i].getAttribute('data-node') === id;
      buttons[i].setAttribute('aria-checked', on ? 'true' : 'false');
      buttons[i].tabIndex = on ? 0 : -1;
    }
    var articles = document.querySelectorAll('#architecture-detail article');
    for (var a = 0; a < articles.length; a++) {
      articles[a].classList.toggle('is-current', articles[a].getAttribute('data-node') === id);
    }
    var nodes = document.querySelectorAll('.arch-svg [data-node]');
    for (var n = 0; n < nodes.length; n++) {
      var nodeId = nodes[n].getAttribute('data-node');
      nodes[n].classList.toggle('is-on', nodeId === id);
      nodes[n].classList.toggle('is-linked', nodeId !== id && connected(id, nodeId));
    }
    var edges = document.querySelectorAll('.arch-svg .edge');
    for (var e = 0; e < edges.length; e++) {
      var from = edges[e].getAttribute('data-a');
      var to = edges[e].getAttribute('data-b');
      edges[e].classList.toggle('is-on', from === id || to === id);
    }
  }

  function moveNode(current, delta) {
    var buttons = Array.prototype.slice.call(document.querySelectorAll('#architecture-picker [data-node]'));
    var index = buttons.indexOf(current);
    if (index < 0) { return; }
    var next = buttons[Math.max(0, Math.min(buttons.length - 1, index + delta))];
    selectNode(next.getAttribute('data-node'));
    next.focus();
  }

  var picker = document.getElementById('architecture-picker');
  if (picker) {
    picker.addEventListener('click', function (event) {
      var button = event.target.closest('[data-node]');
      if (button) { selectNode(button.getAttribute('data-node')); }
    });
    picker.addEventListener('keydown', function (event) {
      var button = event.target.closest('[data-node]');
      if (!button) { return; }
      if (event.key === 'ArrowRight' || event.key === 'ArrowDown') {
        event.preventDefault();
        moveNode(button, 1);
      } else if (event.key === 'ArrowLeft' || event.key === 'ArrowUp') {
        event.preventDefault();
        moveNode(button, -1);
      }
    });
    // Las cajas del dibujo hacen lo mismo que los botones. No entran en el orden del
    // teclado: los botones ya lo cubren y repetirlas duplicaría cada parada.
    document.querySelectorAll('.arch-svg').forEach(function (svg) {
      svg.addEventListener('click', function (event) {
        var node = event.target.closest('[data-node]');
        if (node) { selectNode(node.getAttribute('data-node')); }
      });
    });
    var initial = picker.querySelector('[aria-checked="true"]') || picker.querySelector('[data-node]');
    if (initial) { selectNode(initial.getAttribute('data-node')); }
  }

  function showStep(flow, button) {
    var buttons = flow.querySelectorAll('ol button');
    for (var i = 0; i < buttons.length; i++) {
      if (buttons[i] === button) {
        buttons[i].setAttribute('aria-current', 'step');
      } else {
        buttons[i].removeAttribute('aria-current');
      }
    }
    var svg = flow.querySelector('.flow-svg');
    if (!svg) { return; }
    // El recorrido sale del texto del paso («Web → API»): el dibujo no puede decir otra cosa.
    var names = button.querySelector('.route').textContent.trim().split(' → ');
    var width = names.length > 2 ? 130 : 164;
    var gap = names.length > 2 ? 57 : 176;
    var left = function (index) { return 8 + index * (width + gap); };
    svg.querySelectorAll('.hop').forEach(function (hop, index) {
      hop.style.display = index < names.length ? '' : 'none';
      hop.querySelector('rect').setAttribute('x', left(index));
      hop.querySelector('rect').setAttribute('width', width);
      hop.querySelector('text').setAttribute('x', left(index) + width / 2);
      hop.querySelector('text').textContent = names[index] || '';
    });
    svg.querySelectorAll('.arrow').forEach(function (arrow, index) {
      arrow.style.display = index < names.length - 1 ? '' : 'none';
      arrow.setAttribute('d', 'M' + (left(index) + width + 6) + ' 69 H' + (left(index + 1) - 6));
    });
    var label = svg.querySelector('.arrow-label');
    label.textContent = button.getAttribute('data-label') || '';
    // Con un solo participante no hay flecha: la etiqueta va sobre su recuadro.
    label.setAttribute('x', names.length === 1 ? left(0) + width / 2 : 260);
  }

  function moveStep(button, delta) {
    var flow = button.closest('.flow');
    var buttons = Array.prototype.slice.call(flow.querySelectorAll('ol button'));
    var index = buttons.indexOf(button);
    if (index < 0) { return; }
    var next = buttons[Math.max(0, Math.min(buttons.length - 1, index + delta))];
    showStep(flow, next);
    next.focus();
  }

  var flows = document.querySelectorAll('.flow');
  for (var f = 0; f < flows.length; f++) {
    var flow = flows[f];
    var first = flow.querySelector('ol button[aria-current="step"]') || flow.querySelector('ol button');
    if (first) { showStep(flow, first); }
    flow.addEventListener('click', function (event) {
      var button = event.target.closest('ol button');
      if (button) { showStep(button.closest('.flow'), button); }
    });
    flow.addEventListener('keydown', function (event) {
      var button = event.target.closest('ol button');
      if (!button) { return; }
      if (event.key === 'ArrowDown' || event.key === 'ArrowRight') {
        event.preventDefault();
        moveStep(button, 1);
      } else if (event.key === 'ArrowUp' || event.key === 'ArrowLeft') {
        event.preventDefault();
        moveStep(button, -1);
      }
    });
  }

  document.documentElement.classList.add('diagrams');
})();
