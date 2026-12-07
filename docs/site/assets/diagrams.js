// Diagramas del sitio (D02): arquitectura y flujos. Script clásico, sin módulos ni fetch,
// porque la página se abre con file://. No usa innerHTML: el texto ya está en el HTML
// y aquí solo se crean nodos y cambian clases, aria y textContent (OWASP, DOM based XSS Prevention Cheat Sheet).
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

  // ---- Flujos: diagrama de secuencia ----
  // Se dibuja a partir de la lista de pasos del HTML («Web → API»): hay una sola fuente y
  // sin JavaScript, o al imprimir, queda la lista completa.
  var SVG = 'http://www.w3.org/2000/svg';
  var actors = [
    ['Atacante', 'attack'], ['App TOTP', 'muted'], ['Autenticador', 'muted'], ['Navegador', 'muted'],
    ['Web', 'web'], ['Identidad', 'identity'], ['identity.db', 'data'], ['API', 'api'], ['api.db', 'data']
  ];
  var VIEW = 916, GUTTER = 236, HEAD = 62, HOP = 30;
  var PLAY_MS = 6000, HOP_MS = 650;
  var calm = window.matchMedia('(prefers-reduced-motion: reduce)');

  function draw(parent, name, attributes, text) {
    var node = document.createElementNS(SVG, name);
    Object.keys(attributes).forEach(function (key) { node.setAttribute(key, attributes[key]); });
    if (text) { node.textContent = text; }
    parent.appendChild(node);
    return node;
  }

  function wrap(text, max) {
    return text.split(' ').reduce(function (lines, word) {
      var last = lines[lines.length - 1];
      if (last && (last + ' ' + word).length <= max) { lines[lines.length - 1] = last + ' ' + word; } else { lines.push(word); }
      return lines;
    }, []);
  }

  function colorOf(name) {
    return actors.filter(function (actor) { return actor[0] === name; })[0][1];
  }

  function buildFlow(flow) {
    var list = flow.querySelector('ol');
    var buttons = Array.prototype.slice.call(list.querySelectorAll('button'));
    var routes = buttons.map(function (button) {
      return button.querySelector('.route').textContent.trim().split(' → ');
    });
    var names = actors.map(function (actor) { return actor[0]; }).filter(function (name) {
      return routes.some(function (route) { return route.indexOf(name) >= 0; });
    });
    var column = (VIEW - GUTTER) / names.length;
    var x = function (name) { return GUTTER + column * (names.indexOf(name) + 0.5); };
    var heights = routes.map(function (route) { return 28 + HOP * Math.max(1, route.length - 1); });
    var total = heights.reduce(function (sum, height) { return sum + height; }, HEAD + 8);

    var scroll = document.createElement('div');
    scroll.className = 'seq-scroll';
    var svg = draw(scroll, 'svg', { 'class': 'seq', viewBox: '0 0 ' + VIEW + ' ' + total, 'aria-hidden': 'true' });
    var bands = draw(svg, 'g', {});
    names.forEach(function (name) {
      draw(svg, 'line', { 'class': 'life c-' + colorOf(name), x1: x(name), x2: x(name), y1: 44, y2: total });
    });

    var top = HEAD;
    var rows = routes.map(function (route, index) {
      var height = heights[index];
      var band = draw(bands, 'rect', { 'class': 'band', x: 0, y: top, width: VIEW, height: height, rx: 8 });
      var row = draw(svg, 'g', { 'class': 'row' });
      draw(row, 'rect', { 'class': 'hit', x: 0, y: top, width: VIEW, height: height });
      var middle = top + height / 2;
      draw(row, 'circle', { 'class': 'badge', cx: 20, cy: middle, r: 12 });
      draw(row, 'text', { 'class': 'number', x: 20, y: middle + 4.5, 'text-anchor': 'middle' }, String(index + 1));
      var lines = wrap(buttons[index].querySelector('.act').textContent.trim(), 27);
      lines.forEach(function (line, at) {
        draw(row, 'text', { 'class': 'act-name', x: 42, y: middle + 4.5 + (at - (lines.length - 1) / 2) * 16 }, line);
      });

      // Un mensaje por flecha, separados con « | ».
      var labels = (buttons[index].getAttribute('data-label') || '').split(' | ');
      var hops = [];
      if (route.length === 1) {
        // Trabajo interno: un lazo sobre su propia línea, hacia el lado donde cabe el texto.
        var side = names.indexOf(route[0]) === names.length - 1 ? -1 : 1;
        var from = x(route[0]);
        var loop = draw(row, 'g', { 'class': 'hop c-' + colorOf(route[0]), 'data-from': route[0], 'data-to': route[0] });
        hops.push(draw(loop, 'path', { 'class': 'line', d: 'M' + from + ' ' + (middle - 10) + ' h' + 26 * side + ' v20 H' + (from + 2 * side) }));
        draw(loop, 'path', { 'class': 'tip', d: 'M' + from + ' ' + (middle + 10) + ' l' + 9 * side + ' -5 v10 z' });
        draw(row, 'text', { 'class': 'msg', x: from + 34 * side, y: middle + 4, 'text-anchor': side > 0 ? 'start' : 'end' }, labels[0]);
      }
      for (var at = 0; at < route.length - 1; at++) {
        var start = x(route[at]);
        var end = x(route[at + 1]);
        var y = top + 30 + HOP * at;
        var way = end > start ? 1 : -1;
        var hop = draw(row, 'g', { 'class': 'hop c-' + colorOf(route[at]), 'data-from': route[at], 'data-to': route[at + 1] });
        hops.push(draw(hop, 'path', { 'class': 'line', d: 'M' + start + ' ' + y + ' H' + (end - 2 * way) }));
        draw(hop, 'path', { 'class': 'tip', d: 'M' + end + ' ' + y + ' l' + -9 * way + ' -5 v10 z' });
        draw(hop, 'circle', { 'class': 'start', cx: start, cy: y, r: 3.5 });
        draw(row, 'text', { 'class': 'msg', x: (start + end) / 2, y: y - 8, 'text-anchor': 'middle' }, labels[at]);
      }
      row.addEventListener('click', function () { pause(); show(index, true); });
      top += height;
      return { row: row, band: band, hops: hops };
    });
    var dot = draw(svg, 'circle', { 'class': 'dot', r: 6 });
    // Los nombres van al final para quedar encima, y bajan con la página: sin ellos a la
    // vista, en un flujo largo no se sabría de quién es cada columna.
    var header = draw(svg, 'g', { 'class': 'seq-head' });
    draw(header, 'rect', { 'class': 'cover', x: 0, y: 0, width: VIEW, height: 50 });
    var heads = names.map(function (name) {
      var group = draw(header, 'g', { 'class': 'actor c-' + colorOf(name), 'data-actor': name });
      draw(group, 'rect', { x: x(name) - 53, y: 8, width: 106, height: 36, rx: 8 });
      draw(group, 'text', { x: x(name), y: 31, 'text-anchor': 'middle' }, name);
      return group;
    });
    var bannerHeight = function () { return document.querySelector('.top').offsetHeight; };
    var stick = function () {
      var box = svg.getBoundingClientRect();
      if (!box.width) { return; }
      var offset = (bannerHeight() - box.top) * VIEW / box.width;
      header.setAttribute('transform', 'translate(0 ' + Math.max(0, Math.min(total - 110, offset)) + ')');
    };
    window.addEventListener('scroll', stick, { passive: true });
    window.addEventListener('resize', stick);

    // Controles y explicación van juntos, pegados abajo: así el porqué no se pierde de vista.
    var dock = document.createElement('div');
    dock.className = 'seq-dock';
    var bar = document.createElement('div');
    bar.className = 'seq-bar';
    var control = function (name, text, action) {
      var button = document.createElement('button');
      button.type = 'button';
      button.className = name;
      button.textContent = text;
      button.addEventListener('click', action);
      bar.appendChild(button);
      return button;
    };
    var play = control('seq-play', '▶ Reproducir', function () {
      if (timer) { pause(); return; }
      play.textContent = '❚❚ Pausar';
      timer = window.setInterval(function () {
        if (current === buttons.length - 1) { pause(); } else { show(current + 1, true); }
      }, PLAY_MS);
      show(current === buttons.length - 1 ? 0 : current, true);
    });
    var previous = control('seq-prev', '← Anterior', function () { pause(); show(current - 1, true); });
    var next = control('seq-next', 'Siguiente →', function () { pause(); show(current + 1, true); });
    var status = document.createElement('span');
    status.className = 'seq-status';
    status.setAttribute('role', 'status');
    bar.appendChild(status);
    var all = control('seq-all', 'Ver todo el texto', function () {
      pause();
      var open = flow.classList.toggle('all');
      all.setAttribute('aria-pressed', String(open));
    });
    all.setAttribute('aria-pressed', 'false');
    flow.insertBefore(scroll, list);
    flow.insertBefore(dock, list);
    dock.appendChild(bar);
    dock.appendChild(list);

    var current = 0;
    var timer = 0;
    var frame = 0;

    function pause() {
      window.clearInterval(timer);
      timer = 0;
      play.textContent = '▶ Reproducir';
    }

    // El punto recorre las flechas del paso. Con «reducir movimiento» no se anima.
    function travel(hops) {
      window.cancelAnimationFrame(frame);
      dot.classList.remove('on');
      if (calm.matches) { return; }
      var began = performance.now();
      var tick = function (now) {
        var progress = Math.max(0, now - began) / HOP_MS;
        var at = Math.floor(progress);
        if (at >= hops.length) { dot.classList.remove('on'); return; }
        var point = hops[at].getPointAtLength(hops[at].getTotalLength() * (progress - at));
        dot.setAttribute('cx', point.x);
        dot.setAttribute('cy', point.y);
        dot.setAttribute('class', 'dot on ' + hops[at].parentNode.getAttribute('class').replace('hop ', ''));
        frame = window.requestAnimationFrame(tick);
      };
      frame = window.requestAnimationFrame(tick);
    }

    function reveal(index) {
      var box = rows[index].band.getBoundingClientRect();
      var ceiling = bannerHeight() + 50 * svg.getBoundingClientRect().width / VIEW;
      var floor = window.innerHeight - (flow.classList.contains('all') ? 0 : dock.offsetHeight) - 8;
      var move = box.bottom > floor ? box.bottom - floor : box.top < ceiling ? box.top - ceiling : 0;
      if (move) { window.scrollBy({ top: move, behavior: calm.matches ? 'auto' : 'smooth' }); }
      var scale = svg.getBoundingClientRect().width / VIEW;
      var xs = routes[index].map(x);
      scroll.scrollLeft = (Math.min.apply(null, xs) + Math.max.apply(null, xs)) / 2 * scale - scroll.clientWidth / 2;
    }

    function show(index, moved) {
      current = Math.max(0, Math.min(buttons.length - 1, index));
      buttons.forEach(function (button, at) {
        if (at === current) { button.setAttribute('aria-current', 'step'); } else { button.removeAttribute('aria-current'); }
        button.parentNode.classList.toggle('is-current', at === current);
        rows[at].row.classList.toggle('on', at === current);
        rows[at].band.classList.toggle('on', at === current);
      });
      heads.forEach(function (head) {
        head.classList.toggle('on', routes[current].indexOf(head.getAttribute('data-actor')) >= 0);
      });
      status.textContent = 'Paso ' + (current + 1) + ' de ' + buttons.length;
      // aria-disabled y no disabled: un botón desactivado pierde el foco del teclado.
      previous.setAttribute('aria-disabled', String(current === 0));
      next.setAttribute('aria-disabled', String(current === buttons.length - 1));
      if (moved) { reveal(current); travel(rows[current].hops); }
    }

    list.addEventListener('click', function (event) {
      var button = event.target.closest('button');
      if (button) { pause(); show(buttons.indexOf(button), true); }
    });
    list.addEventListener('keydown', function (event) {
      var delta = { ArrowDown: 1, ArrowRight: 1, ArrowUp: -1, ArrowLeft: -1 }[event.key];
      if (!delta || !event.target.closest('button')) { return; }
      event.preventDefault();
      pause();
      show(current + delta, true);
      buttons[current].focus({ preventScroll: !flow.classList.contains('all') });
    });
    window.addEventListener('hashchange', pause);
    show(0, false);
  }

  document.querySelectorAll('.flow').forEach(buildFlow);

  document.documentElement.classList.add('diagrams');
})();
