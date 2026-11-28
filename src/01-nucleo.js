/* ═════ Núcleo del prototipo: utilidades, roles, menú, enrutador, diálogos ═════ */
const $ = (s, r = document) => r.querySelector(s);
const $$ = (s, r = document) => [...r.querySelectorAll(s)];
const V = {};                      /* registro de vistas: V.nombre = { migas, hu, html, init } */
const iconos = () => { try { window.lucide && lucide.createIcons(); } catch (e) {} };
const guarda = (k, v) => { try { localStorage.setItem('sgdi-' + k, v); } catch (e) {} };
const lee = (k) => { try { return localStorage.getItem('sgdi-' + k); } catch (e) { return null; } };
const esperar = (ms) => new Promise(r => setTimeout(r, ms));
const fmtHora = new Intl.DateTimeFormat('es-CR', { timeZone: 'America/Costa_Rica', hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: false });
const fmtFecha = new Intl.DateTimeFormat('es-CR', { timeZone: 'America/Costa_Rica', weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
const hu = (...c) => `<div class="trazas"><span>Historias:</span>${c.map(x => `<span class="hu">${x}</span>`).join('')}</div>`;
const cab = (ceja, titulo, texto, hus, acciones = '') => `<div class="pagina-cab"><div><div class="ceja">${ceja}</div><h1>${titulo}</h1>${texto ? `<p>${texto}</p>` : ''}${hus ? hu(...hus) : ''}</div>${acciones ? `<div class="fila-btn">${acciones}</div>` : ''}</div>`;
const pest = (grupo, items, sel = 0) => `<div class="pestanas" role="tablist" data-grupo="${grupo}">${items.map((t, i) => { const [k, n, c] = Array.isArray(t) ? t : [t, t]; return `<button role="tab" type="button" aria-selected="${i === sel}" data-t="${k}">${n}${c != null ? ` <span class="n">${c}</span>` : ''}</button>`; }).join('')}</div>`;
const pastilla = (txt, tipo = '', ico = '') => `<span class="pastilla ${tipo}">${ico ? `<i data-lucide="${ico}"></i>` : ''}${txt}</span>`;

function tostada(msg, tipo = 'info') {
  const t = document.createElement('div');
  t.className = 'tostada ' + tipo;
  const ico = { ok: 'circle-check', error: 'circle-x', aviso: 'triangle-alert', info: 'info' }[tipo];
  t.innerHTML = `<i data-lucide="${ico}"></i><div>${msg}</div>`;
  $('#tostadas').appendChild(t); iconos();
  setTimeout(() => t.remove(), 4500);
}

/* Diálogo genérico y cajón lateral */
function dialogo({ titulo, sub = '', cuerpo, pie }) {
  $('#gen-tit').textContent = titulo; $('#gen-sub').textContent = sub;
  $('#gen-cuerpo').innerHTML = cuerpo;
  $('#gen-pie').innerHTML = pie || '<button class="btn" type="button" data-cerrar>Cerrar</button>';
  $('#dlg-generico').showModal(); iconos();
}
function abrirCajon(titulo, sub, html) {
  const r = $('#cajon-raiz');
  r.innerHTML = `<div class="cajon-fondo" data-cerrar-cajon></div><aside class="cajon" role="dialog" aria-modal="true" aria-label="${titulo}"><div class="cajon-cab"><div><h2>${titulo}</h2><p class="pequeno tenue" style="margin-top:3px">${sub}</p></div><button class="cerrar" type="button" data-cerrar-cajon aria-label="Cerrar"><i data-lucide="x"></i></button></div><div class="cajon-cuerpo">${html}</div></aside>`;
  iconos(); $('.cajon .cerrar', r).focus();
}
const cerrarCajon = () => { $('#cajon-raiz').innerHTML = ''; };

/* ═════ Roles: mínimo privilegio y segregación de funciones ═════ */
const PROYECTO = ['verificar', 'perfil', 'portal'];
const ROLES = {
  revision: { nombre: 'Revisión del prototipo', ini: 'RP', nota: '<b>Vista de revisión:</b> muestra todas las pantallas. Cambie el rol (debajo del nombre, arriba a la derecha) para ver el mínimo privilegio de cada perfil.', vistas: '*' },
  recepcion: { nombre: 'Karla Méndez Soto', ini: 'KM', nota: '<b>Recepción de documentos</b>. Registra, digitaliza y distribuye la correspondencia; no lee el contenido después de distribuirlo.', vistas: ['inicio', 'recepcion', 'captura', 'digitalizacion', 'buscar'] },
  colaborador: { nombre: 'Ana Lucía Vargas', ini: 'AV', nota: 'Colaboradora del área <b>Legal</b>. Ve los documentos de su área según su rol.', vistas: ['inicio', 'redactar', 'captura', 'digitalizacion', 'expediente', 'visor', 'buscar'] },
  jefatura: { nombre: 'Carlos Jiménez Mora', ini: 'CJ', nota: 'Jefatura del área <b>Legal</b>. Aprueba, firma, autoriza accesos y recertifica a su equipo.', vistas: ['inicio', 'redactar', 'captura', 'expediente', 'visor', 'buscar', 'prestamos', 'usuarios', 'roles', 'reportes'] },
  gestor: { nombre: 'María Fernanda Solís', ini: 'MS', nota: '<b>Gestora documental</b>. Dueña funcional del cuadro de clasificación, la retención y la preservación.', vistas: ['inicio', 'expediente', 'visor', 'buscar', 'clasificacion', 'retencion', 'transferencias', 'prestamos', 'preservacion', 'reportes', 'capacitacion'] },
  seguridad: { nombre: 'Diego Araya Brenes', ini: 'DA', nota: '<b>Oficial de seguridad</b>. Políticas de acceso, claves, DLP, bitácora e IA. No administra la plataforma.', vistas: ['inicio', 'buscar', 'usuarios', 'roles', 'bitacora', 'almacenamiento', 'ia', 'reportes', 'operacion'] },
  admin: { nombre: 'Sofía Mena Quesada', ini: 'SM', nota: '<b>Administradora de plataforma</b>. Configura almacenamiento e integraciones. No puede consultar la bitácora ni leer documentos confidenciales.', vistas: ['inicio', 'usuarios', 'almacenamiento', 'parametros', 'integraciones', 'preservacion', 'operacion', 'capacitacion'] },
  auditor: { nombre: 'Lic. Marco Ureña', ini: 'MU', nota: '<b>Auditoría interna</b>. Solo lectura, acceso temporal hasta el 15/12/2026.', vistas: ['inicio', 'expediente', 'visor', 'buscar', 'bitacora', 'reportes'] }
};
let rol = 'revision';
let sesion = true;
const puede = (v) => ROLES[rol].vistas === '*' || PROYECTO.includes(v) || ROLES[rol].vistas.includes(v);

const MENU = [
  ['Trabajo', [['inicio', 'layout-dashboard', 'Inicio', 12], ['redactar', 'file-pen-line', 'Redactar documento'], ['captura', 'file-plus-2', 'Registrar documento'], ['recepcion', 'inbox', 'Recepción y distribución', 9], ['digitalizacion', 'scan-line', 'Digitalización'], ['expediente', 'folder-open', 'Expedientes'], ['visor', 'file-text', 'Visor de documentos'], ['buscar', 'search', 'Búsqueda y asistente']]],
  ['Archivo', [['clasificacion', 'folder-tree', 'Cuadro de clasificación'], ['retencion', 'calendar-clock', 'Retención y disposición', 3], ['transferencias', 'package', 'Transferencias', 2], ['prestamos', 'book-open', 'Préstamos y ubicaciones', 2], ['preservacion', 'hard-drive', 'Preservación']]],
  ['Seguridad y auditoría', [['usuarios', 'users', 'Usuarios', 4], ['roles', 'shield-half', 'Roles y privilegios'], ['bitacora', 'scroll-text', 'Bitácora y auditoría'], ['almacenamiento', 'database', 'Almacenamiento y cifrado'], ['ia', 'sparkles', 'Gobernanza de IA']]],
  ['Administración', [['parametros', 'sliders-horizontal', 'Parametrización'], ['integraciones', 'plug', 'Integraciones y migración'], ['reportes', 'chart-column', 'Reportes'], ['operacion', 'gauge', 'Salud del servicio'], ['capacitacion', 'graduation-cap', 'Capacitación']]],
  ['Canales y servicios', [['portal', 'smartphone', 'Portal externo y móvil'], ['verificar', 'qr-code', 'Verificar autenticidad'], ['perfil', 'user-round-cog', 'Mi perfil']]]
];

function pintarMenu() {
  const d = ROLES[rol];
  $('#menu').innerHTML = MENU.map(([g, items]) => {
    const vis = items.filter(([v]) => puede(v));
    if (!vis.length) return '';
    return `<div class="grupo">${g}</div>` + vis.map(([v, ic, n, c]) => `<a href="#${v}" data-v="${v}"><i data-lucide="${ic}"></i>${n}${c ? `<span class="cuenta">${c}</span>` : ''}</a>`).join('');
  }).join('') + `<div class="rol-nota">${d.nota}</div>`;
  $('#mapa-lista').innerHTML = MENU.flatMap(([g, items]) => items).concat([['login', 'log-in', 'Inicio de sesión + MFA']]).map(([v, ic, n]) => `<a href="#${v}" data-cerrar><b><i data-lucide="${ic}"></i>${n}</b><small>${V[v]?.hu || 'P-01 · EP-11'}${puede(v) || v === 'login' ? '' : ' · <i>oculta para este rol</i>'}</small></a>`).join('');
}

function aplicarRol(r) {
  rol = r; const d = ROLES[r];
  $('#usuario-nombre').textContent = d.nombre;
  $('#avatar').textContent = d.ini;
  pintarMenu();
  const actual = location.hash.slice(1) || 'inicio';
  if (actual !== 'login' && !puede(actual)) { tostada('Su rol no tiene acceso a esa sección. El intento se registró en la bitácora.', 'aviso'); location.hash = 'inicio'; }
  else if (sesion) ruta();
}

/* ═════ Enrutador por #hash ═════ */
function ruta() {
  let v = location.hash.slice(1) || 'inicio';
  if (v === 'login') sesion = false;
  if (v === 'login' || (!sesion && v !== 'verificar')) {
    $('#pantalla-login').hidden = false; $('#app').hidden = true;
    $('#login-paso-1').hidden = false; $('#login-paso-2').hidden = true;
    iconos(); return;
  }
  if (!V[v]) v = 'inicio';
  if (sesion && !puede(v)) { tostada('Su rol no tiene acceso a esa sección. El intento se registró en la bitácora.', 'aviso'); v = 'inicio'; history.replaceState(null, '', '#inicio'); }
  $('#pantalla-login').hidden = true; $('#app').hidden = false;
  $('#app').classList.toggle('publico', !sesion);
  const vista = V[v];
  $('#contenido-principal').innerHTML = typeof vista.html === 'function' ? vista.html() : vista.html;
  $$('.menu a[data-v]').forEach(a => { if (a.dataset.v === v) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current'); });
  const partes = (vista.migas || '').split('|');
  $('#migas').innerHTML = partes.map((p, i) => i === partes.length - 1 ? `<b>${p}</b>` : `<span>${p}</span><i data-lucide="chevron-right" style="width:14px;height:14px"></i>`).join('');
  $('#cuerpo').scrollTo({ top: 0 });
  $('#menu').classList.remove('abierto'); $('#btn-menu').setAttribute('aria-expanded', 'false');
  cerrarCajon();
  try { vista.init && vista.init(); } catch (e) { console.error(e); }
  iconos();
}
window.addEventListener('hashchange', ruta);

/* ═════ Delegación de eventos comunes ═════ */
document.addEventListener('click', e => {
  const abre = e.target.closest('[data-dlg]');
  if (abre) { e.preventDefault(); const d = document.getElementById(abre.dataset.dlg); if (d && !d.open) d.showModal(); iconos(); }
  const c = e.target.closest('[data-cerrar]');
  if (c) { const d = c.closest('dialog'); if (d) d.close(); }
  if (e.target.closest('[data-cerrar-cajon]')) cerrarCajon();
  const t = e.target.closest('[data-toast]');
  if (t) tostada(t.dataset.toast, t.dataset.toastTipo || 'info');
  const tab = e.target.closest('.pestanas[data-grupo] button[data-t]');
  if (tab) {
    const cont = tab.closest('.pestanas'), g = cont.dataset.grupo;
    $$('button', cont).forEach(x => x.setAttribute('aria-selected', x === tab));
    $$(`[data-panel^="${g}-"]`).forEach(p => p.hidden = p.dataset.panel !== g + '-' + tab.dataset.t);
    iconos();
  }
  const seg = e.target.closest('.seg[data-libre] button');
  if (seg) $$('button', seg.parentElement).forEach(b => b.setAttribute('aria-pressed', b === seg));
  const chip = e.target.closest('.chip[data-alterna]');
  if (chip) chip.setAttribute('aria-pressed', chip.getAttribute('aria-pressed') !== 'true');
});
document.addEventListener('keydown', e => { if (e.key === 'Escape') cerrarCajon(); });
document.addEventListener('click', e => { const d = e.target; if (d.tagName === 'DIALOG') d.close(); });

/* ═════ Encabezado: reloj, sesión, menú, accesibilidad ═════ */
function saludo() { const h = new Date().getHours(); return h < 12 ? 'Buenos días' : h < 19 ? 'Buenas tardes' : 'Buenas noches'; }
let restante = 900;
setInterval(() => {
  $('#reloj').textContent = fmtHora.format(new Date());
  restante = Math.max(0, restante - 1);
  const m = String(Math.floor(restante / 60)).padStart(2, '0'), s = String(restante % 60).padStart(2, '0');
  $('#sesion-reloj').textContent = m + ':' + s;
  $('#sesion-reloj').style.color = restante < 120 ? 'var(--error)' : '';
  $$('[data-cuenta-reg]').forEach(el => { let n = Math.max(0, +el.dataset.cuentaReg - 1); el.dataset.cuentaReg = n; el.textContent = `${Math.floor(n / 3600)}:${String(Math.floor(n % 3600 / 60)).padStart(2, '0')}:${String(n % 60).padStart(2, '0')}`; });
  if (restante === 0 && sesion) { tostada('Sesión cerrada por inactividad (15 min).', 'aviso'); location.hash = 'login'; restante = 900; }
}, 1000);
['click', 'keydown'].forEach(ev => document.addEventListener(ev, () => { restante = 900; }));

$('#btn-menu').addEventListener('click', () => { const m = $('#menu'); m.classList.toggle('abierto'); $('#btn-menu').setAttribute('aria-expanded', m.classList.contains('abierto')); });
$('#rol').addEventListener('change', e => { aplicarRol(e.target.value); tostada('Viendo el prototipo como: ' + e.target.selectedOptions[0].text); });
$('#btn-salir').addEventListener('click', () => { location.hash = 'login'; });

const pop = $('#pop-acc');
$('#btn-acc').addEventListener('click', e => { e.stopPropagation(); pop.hidden = !pop.hidden; $('#btn-acc').setAttribute('aria-expanded', !pop.hidden); });
document.addEventListener('click', e => { if (!pop.hidden && !pop.contains(e.target) && !e.target.closest('#btn-acc')) pop.hidden = true; });
function setSeg(cont, attr, val) { $$(`#${cont} button`).forEach(b => b.setAttribute('aria-pressed', b.dataset[attr] === val)); }
function aplicarEscala(v) { document.documentElement.style.setProperty('--escala', v); setSeg('seg-escala', 'escala', v); guarda('escala', v); }
function aplicarTema(v) { if (v) document.documentElement.setAttribute('data-theme', v); else document.documentElement.removeAttribute('data-theme'); setSeg('seg-tema', 'tema', v); guarda('tema', v); }
$$('#seg-escala button').forEach(b => b.addEventListener('click', () => aplicarEscala(b.dataset.escala)));
$$('#seg-tema button').forEach(b => b.addEventListener('click', () => aplicarTema(b.dataset.tema)));
$('#acc-contraste').addEventListener('change', e => { document.documentElement.classList.toggle('alto-contraste', e.target.checked); guarda('contraste', e.target.checked ? '1' : ''); });
$('#acc-movimiento').addEventListener('change', e => { document.documentElement.classList.toggle('sin-movimiento', e.target.checked); guarda('mov', e.target.checked ? '1' : ''); });
if (lee('escala')) aplicarEscala(lee('escala'));
if (lee('tema')) aplicarTema(lee('tema'));
if (lee('contraste')) { $('#acc-contraste').checked = true; document.documentElement.classList.add('alto-contraste'); }
if (lee('mov')) { $('#acc-movimiento').checked = true; document.documentElement.classList.add('sin-movimiento'); }
$('#form-buscar-rapido').addEventListener('submit', e => { e.preventDefault(); window.__consulta = $('#buscar-rapido').value.trim(); location.hash = 'buscar'; });

/* ═════ Inicio de sesión ═════ */
$('#btn-entra').addEventListener('click', () => { $('#login-paso-1').hidden = true; $('#login-paso-2').hidden = false; iconos(); });
$('#volver-login').addEventListener('click', e => { e.preventDefault(); $('#login-paso-1').hidden = false; $('#login-paso-2').hidden = true; });
$('#btn-mfa').addEventListener('click', () => { sesion = true; restante = 900; if (location.hash === '#inicio') ruta(); else location.hash = 'inicio'; tostada('Sesión iniciada con doble factor. Inicio registrado en la bitácora.', 'ok'); });

/* ═════ Firma digital (HU-FIR-001: tres escenarios) ═════ */
const POR_FIRMAR = [
  ['Contrato marco de servicios', 'LEG-CON-0188-2026', 'EXP-LEG-2026-0042', 'Vence hoy', 'error'],
  ['Adenda de precios 2027', 'LEG-ADE-0061-2026', 'EXP-LEG-2026-0039', 'En 2 días hábiles', 'aviso'],
  ['Carta de terminación anticipada', 'LEG-CAR-0244-2026', 'EXP-LEG-2025-0117', 'En 4 días hábiles', ''],
  ['Lista de remisión TR-2026-015', 'GD-LR-0004-2026', 'Transferencia', 'En 6 días hábiles', '']
];
function abrirFirma(modo) {
  $('#firma-paso-1').hidden = false; $('#firma-paso-2').hidden = true;
  $('#firma-consiento').checked = false; $('#btn-firma-sig').disabled = true;
  $('#firma-titular').textContent = rol === 'revision' ? 'Ana Lucía Vargas Rojas' : ROLES[rol].nombre;
  const lote = modo === 'lote';
  $('#firma-tit').textContent = lote ? 'Firmar por lote' : 'Firmar digitalmente';
  $('#firma-docs').innerHTML = lote
    ? `<div class="pequeno tenue" style="margin-bottom:6px">Quite los documentos que no desea firmar. Cada uno registra su propia firma y su propio evento.</div>` + POR_FIRMAR.map(([t, n]) => `<label class="interruptor" style="justify-content:flex-start;gap:10px;padding:6px 0;border-bottom:1px solid var(--borde-suave)"><input type="checkbox" checked><span><b>${t}</b> <span class="mono tenue">${n}</span></span></label>`).join('')
    : `<div class="lista"><div><span class="ico-c"><i data-lucide="file-text"></i></span><div class="txt"><b>Contrato marco de servicios</b><small>LEG-CON-0188-2026 · PDF/A-2b · definitivo · folio 014</small></div><a class="btn fantasma chico" href="#visor" data-cerrar>Revisar</a></div></div>`;
  $('#dlg-firma').showModal(); iconos();
}
document.addEventListener('click', e => { const b = e.target.closest('[data-firma]'); if (b) abrirFirma(b.dataset.firma); });
$('#firma-consiento').addEventListener('change', e => { $('#btn-firma-sig').disabled = !e.target.checked; });
$('#btn-firma-sig').addEventListener('click', async () => {
  $('#firma-paso-1').hidden = true; $('#firma-paso-2').hidden = false;
  const esc = $('#firma-escenario').value;
  const pasos = ['Validando la cadena de confianza del certificado', 'Consultando revocación (OCSP/CRL)', 'Aplicando la firma PAdES con el componente oficial', 'Solicitando el sello de tiempo a la TSA', 'Cifrando la nueva versión y guardándola en el proveedor', 'Registrando la bitácora y el evento PREMIS'];
  const falla = esc === 'revocado' ? 1 : esc === 'tsa' ? 3 : -1;
  const cont = $('#firma-proceso'); cont.innerHTML = ''; $('#firma-final').innerHTML = ''; $('#btn-firma-cerrar').disabled = true;
  for (let i = 0; i < pasos.length; i++) {
    const fila = document.createElement('div');
    fila.innerHTML = `<span class="giro"></span>${pasos[i]}<span class="estado pastilla">En curso</span>`;
    cont.appendChild(fila); await esperar(550);
    if (i === falla) {
      const rev = esc === 'revocado';
      fila.innerHTML = `<i data-lucide="${rev ? 'circle-x' : 'clock'}" style="color:var(--${rev ? 'error' : 'aviso'})"></i>${pasos[i]}<span class="estado pastilla ${rev ? 'error' : 'aviso'}">${rev ? 'Revocado' : 'Sin respuesta'}</span>`;
      $('#firma-final').innerHTML = rev
        ? `<div class="aviso-banda error pequeno"><i data-lucide="shield-x"></i><div><b>No se firmó.</b> Su certificado aparece revocado en la consulta OCSP. Solicite uno nuevo. El intento quedó en la bitácora.</div></div>`
        : `<div class="aviso-banda aviso pequeno"><i data-lucide="refresh-cw"></i><div><b>Firma en cola.</b> La TSA no respondió. El sistema reintentará cada 5 minutos y el documento no figurará como firmado hasta tener el sello de tiempo.</div></div>`;
      $('#btn-firma-cerrar').disabled = false; iconos(); return;
    }
    fila.innerHTML = `<i data-lucide="circle-check" style="color:var(--ok)"></i>${pasos[i]}<span class="estado pastilla ok">Listo</span>`; iconos();
  }
  $('#firma-final').innerHTML = `<div class="aviso-banda ok pequeno"><i data-lucide="badge-check"></i><div><b>Documento firmado.</b> PAdES-LT con sello de tiempo. El informe de validación se guardó como metadato y se notificó a las partes.</div></div>`;
  $('#btn-firma-cerrar').disabled = false; iconos();
});
