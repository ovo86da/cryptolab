// Comportamiento del sitio de documentación (D01): índice, una sección a la vez, buscador,
// tema, color de los bloques y botón de copiar. Es un script clásico, sin módulos ES ni fetch: con file:// el
// navegador bloquea los dos. Por eso el buscador lee la propia página y no un índice aparte.
// Todo texto se inserta con textContent, nunca con innerHTML: lo que se escribe en el
// buscador no puede convertirse en HTML (OWASP, DOM based XSS Prevention Cheat Sheet).
(function () {
  'use strict';

  var root = document.documentElement;
  var sections = Array.prototype.slice.call(document.querySelectorAll('main > section'));
  var toc = document.getElementById('toc');
  var menu = document.getElementById('menu');

  function element(tag, text, className) {
    var node = document.createElement(tag);
    if (text) { node.textContent = text; }
    if (className) { node.className = className; }
    return node;
  }

  function link(id, text) {
    var node = element('a', text);
    node.setAttribute('href', '#' + id);
    return node;
  }

  // --- Índice: sale de los títulos, así no puede quedar distinto del contenido. ---
  var list = element('ul');
  sections.forEach(function (section) {
    var item = element('li');
    item.appendChild(link(section.id, section.querySelector('h1').textContent));
    var children = element('ul');
    section.querySelectorAll('h2[id]').forEach(function (heading) {
      var child = element('li');
      child.appendChild(link(heading.id, heading.textContent));
      children.appendChild(child);
    });
    if (children.childNodes.length > 0) { item.appendChild(children); }
    list.appendChild(item);
  });
  toc.replaceChildren(list);

  // --- Anterior y siguiente ---
  sections.forEach(function (section, index) {
    var pager = element('nav', '', 'pager');
    pager.setAttribute('aria-label', 'Sección anterior y siguiente');
    [[sections[index - 1], '← '], [sections[index + 1], '']].forEach(function (pair, side) {
      var target = pair[0];
      var slot = element('span');
      if (target) {
        var title = target.querySelector('h1').textContent;
        slot.appendChild(link(target.id, side === 0 ? '← ' + title : title + ' →'));
      }
      pager.appendChild(slot);
    });
    section.appendChild(pager);
  });

  // --- Una sección a la vez, según el # de la dirección ---
  function show() {
    var id = '';
    try { id = decodeURIComponent(location.hash.slice(1)); } catch (error) { id = ''; }
    var target = document.getElementById(id);
    var current = target ? target.closest('main > section') : null;
    if (!current) {
      // "Saltar al contenido" apunta a main: no cambia de sección.
      if (id === 'content' && document.querySelector('main > section.current')) { return; }
      current = sections[0];
      target = null;
    }
    sections.forEach(function (section) { section.classList.toggle('current', section === current); });
    toc.querySelectorAll('li').forEach(function (item) {
      var anchor = item.querySelector(':scope > a');
      var mine = anchor.getAttribute('href') === '#' + current.id;
      if (mine) { anchor.setAttribute('aria-current', 'page'); } else { anchor.removeAttribute('aria-current'); }
      var children = item.querySelector(':scope > ul');
      if (children) { children.hidden = !mine; }
    });
    document.title = current.querySelector('h1').textContent + ' · CryptoLab';
    toc.classList.remove('open');
    menu.setAttribute('aria-expanded', 'false');
    if (target && target !== current) { target.scrollIntoView(); } else { window.scrollTo(0, 0); }
  }
  window.addEventListener('hashchange', show);

  menu.addEventListener('click', function () {
    menu.setAttribute('aria-expanded', String(toc.classList.toggle('open')));
  });

  // --- Tema: el del sistema hasta que se elige uno ---
  // Con file:// algunos navegadores niegan localStorage; el tema cambia igual, pero no se recuerda.
  var themeButton = document.getElementById('theme');
  var system = window.matchMedia('(prefers-color-scheme: dark)');
  function saved() { try { return localStorage.getItem('cryptolab-docs-theme'); } catch (error) { return null; } }
  function applyTheme(theme) {
    root.setAttribute('data-theme', theme);
    themeButton.textContent = theme === 'dark' ? 'Modo claro' : 'Modo oscuro';
  }
  var chosen = saved();
  applyTheme(chosen === 'dark' || chosen === 'light' ? chosen : (system.matches ? 'dark' : 'light'));
  system.addEventListener('change', function () {
    if (!chosen) { applyTheme(system.matches ? 'dark' : 'light'); }
  });
  themeButton.addEventListener('click', function () {
    chosen = root.getAttribute('data-theme') === 'dark' ? 'light' : 'dark';
    applyTheme(chosen);
    try { localStorage.setItem('cryptolab-docs-theme', chosen); } catch (error) { /* no se recuerda */ }
  });

  // --- Buscador: sin distinguir mayúsculas ni tildes ---
  // Va antes de agregar los botones de copiar, para que su texto no entre en los resultados.
  var input = document.getElementById('q');
  var results = document.getElementById('results');
  // Letra por letra, para que las posiciones sigan siendo las del texto original.
  function fold(text) {
    return Array.from(text).map(function (letter) {
      var plain = letter.normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
      return plain.length === letter.length ? plain : letter;
    }).join('');
  }
  var index = [];
  sections.forEach(function (section) {
    var sectionTitle = section.querySelector('h1').textContent;
    var entry = null;
    section.querySelectorAll('h1, h2, h3, p, li, tbody tr, pre, figcaption, summary, dt, dd').forEach(function (node) {
      if (node.closest('.pager')) { return; }
      if (/^H[123]$/.test(node.tagName)) {
        var id = node.tagName === 'H1' ? section.id : node.id;
        if (id) {
          entry = { id: id, title: node.textContent, section: sectionTitle, text: '' };
          index.push(entry);
          return;
        }
      }
      // Un elemento dentro de otro ya recogido se repetiría.
      if (node.parentElement.closest('li, tr, dd')) { return; }
      var parts = node.tagName === 'TR' ? Array.from(node.cells).map(function (cell) { return cell.textContent; }).join(' · ') : node.textContent;
      entry.text += ' ' + parts.replace(/\s+/g, ' ').trim();
    });
  });
  index.forEach(function (entry) {
    entry.foldedTitle = fold(entry.title);
    entry.foldedText = fold(entry.text);
  });

  function search() {
    var query = fold(input.value.trim());
    results.replaceChildren();
    results.hidden = query.length < 2;
    if (results.hidden) { return; }
    var words = query.split(/\s+/);
    var found = index.filter(function (entry) {
      return words.every(function (word) { return entry.foldedTitle.includes(word) || entry.foldedText.includes(word); });
    });
    function score(entry) { return words.filter(function (word) { return entry.foldedTitle.includes(word); }).length; }
    found.sort(function (a, b) { return score(b) - score(a); });
    found.slice(0, 12).forEach(function (entry) {
      var item = element('li');
      var anchor = link(entry.id, entry.title);
      var detail = element('small', entry.section === entry.title ? '' : entry.section + ' — ');
      var at = entry.foldedText.indexOf(words[0]);
      if (at >= 0) {
        var start = Math.max(0, at - 45);
        detail.append(
          (start > 0 ? '…' : '') + entry.text.slice(start, at),
          element('mark', entry.text.slice(at, at + words[0].length)),
          entry.text.slice(at + words[0].length, at + 90) + '…');
      }
      anchor.appendChild(detail);
      item.appendChild(anchor);
      results.appendChild(item);
    });
    if (found.length === 0) {
      var empty = element('li');
      empty.appendChild(element('p', 'Sin resultados. Prueba con otra palabra.'));
      results.appendChild(empty);
    }
  }
  function closeSearch() { results.hidden = true; }
  input.addEventListener('input', search);
  input.addEventListener('focus', search);
  results.addEventListener('click', function (event) { if (event.target.closest('a')) { closeSearch(); } });
  document.addEventListener('click', function (event) { if (!event.target.closest('.search')) { closeSearch(); } });
  document.addEventListener('keydown', function (event) {
    var typing = /^(INPUT|TEXTAREA)$/.test(document.activeElement.tagName);
    if (event.key === '/' && !typing) { event.preventDefault(); input.focus(); return; }
    if (!document.activeElement.closest('.search')) { return; }
    if (event.key === 'Escape') { closeSearch(); input.focus(); closeSearch(); return; }
    var links = Array.from(results.querySelectorAll('a'));
    if (results.hidden || links.length === 0) { return; }
    var position = links.indexOf(document.activeElement);
    if (event.key === 'Enter' && position < 0) { event.preventDefault(); links[0].click(); }
    if (event.key === 'ArrowDown') { event.preventDefault(); links[Math.min(position + 1, links.length - 1)].focus(); }
    if (event.key === 'ArrowUp') { event.preventDefault(); (position > 0 ? links[position - 1] : input).focus(); }
  });

  // --- Color de los bloques ---
  // Parte el texto en trozos y le da una clase a cada uno. El texto no cambia: copiar y buscar
  // siguen igual, y sin JavaScript el bloque se lee en un solo color.
  var subcommands = /^(git|dotnet|npm|npx|brew|docker)$/;
  var sqlToken = /('[^']*')|\b(SELECT|AS|FROM|WHERE|IN|ORDER|BY|DESC|LIMIT|CREATE|TRIGGER|IF|NOT|EXISTS|BEFORE|UPDATE|ON|BEGIN|END|RAISE|ABORT|SET)\b/g;

  function paint(target, text, pattern, classes) {
    var last = 0;
    text.replace(pattern, function (match) {
      var groups = Array.prototype.slice.call(arguments, 1, 1 + classes.length);
      var at = arguments[1 + classes.length];
      target.append(text.slice(last, at), element('span', match, classes[groups.findIndex(Boolean)]));
      last = at + match.length;
      return match;
    });
    target.append(text.slice(last));
  }

  function wordClass(word) {
    if (word === '\\' || word === '--') { return 't-dim'; }
    if (word[0] === '-') { return 't-option'; }
    if (word[0] === '<') { return 't-slot'; }
    if (/^https?:/.test(word)) { return 't-url'; }
    return /[/~]|\.[a-z]/.test(word) ? 't-path' : '';
  }

  function paintCommand(target, text) {
    var previous = '';
    var position = 0; // 0: programa; 1: subcomando; 2: lo demás.
    (text.match(/"[^"]*"|\s+|[^\s"]+/g) || []).forEach(function (token) {
      if (/^\s/.test(token)) {
        // Una línea que sigue a «\» continúa el mismo comando.
        if (token.indexOf('\n') >= 0 && previous !== '\\') { position = 0; }
        target.append(token);
        return;
      }
      if (/^"(SELECT|UPDATE) /.test(token)) {
        paint(target, token, sqlToken, ['t-string', 't-key']);
      } else if (token[0] === '"') {
        target.append(element('span', token, 't-string'));
      } else {
        var name = position === 0 ? 't-cmd' : (position === 1 && /^[a-z][a-z-]*$/.test(token) ? 't-sub' : wordClass(token));
        target.append(name ? element('span', token, name) : token);
      }
      position = position === 0 && subcommands.test(token) ? 1 : 2;
      previous = token;
    });
  }

  document.querySelectorAll('pre > code').forEach(function (code) {
    // Los logs ya traen sus colores en el HTML.
    if (code.children.length > 0) { return; }
    var text = code.textContent;
    code.textContent = '';
    if (!code.parentElement.classList.contains('output')) {
      paintCommand(code, text);
    } else if (/^CREATE /.test(text)) {
      paint(code, text, sqlToken, ['t-string', 't-key']);
    } else {
      // Campos de una plantilla de log, o la letra con que git marca un archivo cambiado o borrado.
      paint(code, text, /(\{\w+\})|^(M)(?= )|^(D)(?= )/gm, ['t-action', 't-warn', 't-bad']);
    }
  });

  // --- Copiar ---
  function copyFallback(text) {
    var area = element('textarea');
    area.value = text;
    area.style.position = 'fixed';
    area.style.opacity = '0';
    document.body.appendChild(area);
    area.select();
    var done = false;
    try { done = document.execCommand('copy'); } catch (error) { done = false; }
    area.remove();
    return done;
  }
  function copy(text) {
    if (navigator.clipboard && navigator.clipboard.writeText) {
      return navigator.clipboard.writeText(text).then(function () { return true; }, function () { return copyFallback(text); });
    }
    return Promise.resolve(copyFallback(text));
  }
  document.querySelectorAll('pre:not(.output)').forEach(function (pre) {
    var box = element('div', '', 'code');
    var button = element('button', 'Copiar');
    button.type = 'button';
    button.setAttribute('aria-live', 'polite');
    pre.replaceWith(box);
    box.append(pre, button);
    button.addEventListener('click', function () {
      copy(pre.textContent.trim()).then(function (done) {
        button.textContent = done ? 'Copiado' : 'Selecciona y copia';
        setTimeout(function () { button.textContent = 'Copiar'; }, 1800);
      });
    });
  });

  root.classList.add('js');
  show();
})();
