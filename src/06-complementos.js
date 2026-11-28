/* ═════ Pantallas que completan las historias de usuario v3 ═════ */

/* ─────────── REDACTAR (producción interna, borradores y versiones) ─────────── */
V.redactar = {
  migas: 'Trabajo|Redactar documento', hu: 'HU-CAP-008 · HU-CAP-010 · HU-IA-010',
  html: `
  ${cab('Producción interna · P-02', 'Redactar documento', 'Cree documentos desde las plantillas de la Empresa con numeración automática. El borrador solo lo modifica quien lo elabora y queda versionado hasta su paso explícito a definitivo.', ['HU-CAP-008', 'HU-CAP-009', 'HU-CAP-010', 'HU-FLU-003', 'HU-IA-010'], `<button class="btn sec" type="button" data-toast="Borrador guardado y cifrado · versión 0.4"><i data-lucide="save"></i>Guardar</button><button class="btn" type="button" id="btn-enviar-rev"><i data-lucide="send"></i>Enviar a revisión</button>`)}
  <div class="rejilla r-principal">
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><div class="fila-btn" style="gap:6px"><span class="mono tenue">LEG-CAR-0419-2026</span>${pastilla('Borrador v0.4', 'aviso')}${pastilla('Plantilla «Carta»')}</div><span class="pequeno tenue">Numeración reservada · se confirma al formalizar</span></div>
        <div class="rejilla-campos" style="margin-bottom:12px">
          <label class="campo"><span>Destinatario <em>*</em></span><input value="Cliente Norte S.A. · Departamento Legal"></label>
          <label class="campo"><span>Asunto <em>*</em></span><input value="Aceptación parcial de la cláusula de penalidades"></label>
        </div>
        <div class="campo"><span><label for="cuerpo-doc">Contenido</label></span>
          <div class="barra-visor" role="toolbar" aria-label="Formato" style="margin:0 0 -1px;border-radius:var(--r-md) var(--r-md) 0 0">${['bold', 'italic', 'list', 'list-ordered', 'table', 'link'].map(i => `<button class="btn-icono" type="button" aria-label="${i}"><i data-lucide="${i}"></i></button>`).join('')}<span class="sep"></span><button class="btn fantasma chico" type="button" data-toast="Sugerencia de redacción generada por IA; revísela antes de usarla"><i data-lucide="sparkles"></i>Sugerir redacción</button></div>
          <textarea id="cuerpo-doc" style="min-height:220px;border-radius:0 0 var(--r-md) var(--r-md)">Estimados señores:

En respuesta a su documento CNORTE-LEG-1103-2026, la Empresa acepta el plazo de preaviso de 60 días para la terminación anticipada. Respecto de la cláusula décima, proponemos limitar las penalidades al 5 % del valor mensual del servicio afectado.

Quedamos atentos a su confirmación para proceder con la firma del contrato.</textarea>
        </div>
        <div class="espacio" style="margin-top:12px"><span class="pequeno tenue">Anexos (heredan clasificación y permisos del principal)</span><button class="btn sec chico" type="button" data-toast="Anexo agregado y vinculado al documento principal"><i data-lucide="paperclip"></i>Agregar anexo</button></div>
        <div class="lista" style="margin-top:8px"><div><span class="ico-c"><i data-lucide="file-spreadsheet"></i></span><div class="txt"><b>Tabla de penalidades propuesta.xlsx</b><small>Anexo 1 · 48 KB · se convierte a PDF/A al formalizar</small></div></div></div>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Acta desde una grabación</h2><p>La transcripción es un insumo: el acta definitiva es siempre la versión revisada y firmada</p></div>${pastilla('IA', 'ia', 'mic')}</div>
        <div class="lista">
          <div><span class="ico-c ia"><i data-lucide="audio-lines"></i></span><div class="txt"><b>Reunión de comité de contratos · 27/11/2026 · 48 min</b><small>Transcrita con identificación de hablantes y marcas de tiempo · confianza 94 %</small></div><button class="btn sec chico" type="button" id="btn-transcripcion">Ver transcripción</button></div>
        </div>
      </div>
    </div>
    <div class="pila">
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Historial de versiones</h2></div>
        <ol class="linea-tiempo">
          <li><b>v0.4 · actual</b><small>Hoy 10:12 · Ana Vargas · ajustó el porcentaje de penalidad</small></li>
          <li><b>v0.3 · devuelta</b><small>Ayer 16:40 · Carlos Jiménez: «Proponer un tope en lugar de eliminar la cláusula»</small></li>
          <li><b>v0.2</b><small>Ayer 11:05 · Ana Vargas</small></li>
          <li><b>v0.1 · creada desde plantilla</b><small>26/11 09:30 · Ana Vargas</small></li>
        </ol>
        <button class="btn sec chico" type="button" style="margin-top:12px" data-toast="Comparación v0.3 → v0.4: 2 párrafos cambiados"><i data-lucide="git-compare"></i>Comparar versiones</button>
      </div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Clasificación</h2></div><dl class="dl"><dt>Serie</dt><dd>LEG-02 Contratos con clientes</dd><dt>Tipo</dt><dd>Carta</dd><dt>Expediente</dt><dd>EXP-LEG-2026-0042</dd><dt>Confidencialidad</dt><dd>Interno</dd><dt>Flujo</dt><dd>Contratos con clientes v7</dd></dl></div>
      <div class="tarjeta"><div class="aviso-banda info pequeno"><i data-lucide="info"></i><div>El paso a <b>definitivo</b> nunca es automático: lo hace la persona autorizada, queda en la bitácora y solo se revierte por un flujo autorizado.</div></div></div>
    </div>
  </div>`,
  init() {
    $('#btn-enviar-rev').addEventListener('click', () => tostada('Enviado a revisión de Carlos Jiménez · plazo 2 días hábiles', 'ok'));
    $('#btn-transcripcion').addEventListener('click', () => abrirCajon('Transcripción · comité de contratos', '27/11/2026 · 48 min · generada por IA, requiere revisión', `
      <div class="aviso-banda ia pequeno"><i data-lucide="sparkles"></i><div>Transcripción automática. Corrija y valide antes de generar el borrador del acta.</div></div>
      ${[['00:02:14', 'Carlos Jiménez', 'Revisemos la respuesta de Cliente Norte sobre las penalidades.'], ['00:03:40', 'Laura Pérez', 'Financieramente un tope del 5 % mensual es aceptable.'], ['00:05:02', 'Gerencia General', 'De acuerdo. Que Legal prepare la carta con esa propuesta.'], ['00:05:30', 'Carlos Jiménez', 'Acuerdo: enviar la carta antes del viernes.']].map(([t, h, x]) => `<div class="firma-item"><div class="fila"><b class="pequeno">${h}</b><span class="mono pequeno tenue">${t}</span></div><span class="pequeno">${x}</span></div>`).join('')}
      <div class="fila-btn"><button class="btn chico" type="button" data-cerrar-cajon data-toast="Borrador de acta creado desde la plantilla «Acta»" data-toast-tipo="ok">Crear borrador de acta</button></div>`));
  }
};

/* ─────────── RECEPCIÓN Y DISTRIBUCIÓN ─────────── */
V.recepcion = {
  migas: 'Trabajo|Recepción y distribución', hu: 'HU-CAP-002 · HU-FLU-004 · HU-NOT-002',
  html: `
  ${cab('Registro único de entrada y salida', 'Recepción y distribución', 'Toda correspondencia recibida obtiene consecutivo, hora y acuse verificable. Recepción la asigna con plazo de respuesta; los vencimientos escalan a la jefatura.', ['HU-CAP-002', 'HU-FLU-004', 'HU-NOT-002', 'HU-INT-003'], `<a class="btn" href="#captura"><i data-lucide="plus"></i>Registrar entrada</a>`)}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="inbox"></i>Recibidos hoy</span><span class="val">37</span><small>22 por correo · 9 en ventanilla · 6 por portal</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="user-round-plus"></i>Por asignar</span><span class="val">9</span><small>El más antiguo: hace 2 h</small></div>
    <div class="tarjeta kpi urgente"><span class="etq"><i data-lucide="timer"></i>Respuestas vencidas</span><span class="val">3</span><small>Escaladas a la jefatura</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="send"></i>Salidas con constancia</span><span class="val">14</span><small>Hoy · 11 con acuse de lectura</small></div>
  </div>
  <div class="tarjeta">
    <div class="tarjeta-cab">${pest('rec', [['asig', 'Por asignar', 9], ['pend', 'Pendientes por área'], ['sal', 'Salidas y constancias']])}</div>
    <div data-panel="rec-asig"><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Registro</th><th>Remitente</th><th>Canal</th><th>Sugerencia de destino</th><th>Plazo</th><th></th></tr></thead><tbody>
      ${[['REC-2026-03321', 'Requerimiento de información', 'Administración Tributaria', 'Correo', 'Finanzas', '5 días hábiles'], ['REC-2026-03320', 'Reclamo por facturación', 'Cliente Sur S.A.', 'Portal', 'Finanzas', '3 días hábiles'], ['REC-2026-03319', 'Oferta de servicios de limpieza', 'Servicios Brillo S.A.', 'Ventanilla', 'Compras', '10 días hábiles'], ['REC-2026-03318', 'Propuesta de contrato', 'Cliente Norte S.A.', 'Correo', 'Legal', '10 días hábiles']].map(([n, a, r, c, d, p]) => `<tr><td><div class="doc"><b class="mono">${n}</b><small>${a}</small></div></td><td class="pequeno">${r}</td><td>${pastilla(c)}</td><td class="pequeno"><span class="origen ia">IA</span> ${d}</td><td class="pequeno">${p}</td><td><div class="fila-btn" data-asig><select class="entrada" style="min-height:32px;padding:.2rem .5rem;width:auto" aria-label="Área destino para ${n}"><option>${d}</option><option>Legal</option><option>Finanzas</option><option>Compras</option><option>Gerencia General</option></select><button class="btn chico" type="button">Asignar</button></div></td></tr>`).join('')}
    </tbody></table></div></div>
    <div data-panel="rec-pend" hidden><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Área</th><th>Pendientes</th><th>Por vencer (2 días)</th><th>Vencidos</th><th>Tiempo medio de respuesta</th></tr></thead><tbody>
      ${[['Legal', 14, 3, 1, '4,1 días'], ['Finanzas', 22, 5, 2, '2,8 días'], ['Compras', 9, 1, 0, '5,2 días'], ['Talento Humano', 6, 0, 0, '1,9 días'], ['Gerencia General', 4, 1, 0, '1,2 días']].map(([a, p, pv, v, t]) => `<tr><td><b>${a}</b></td><td class="num">${p}</td><td class="num">${pv ? pastilla(pv, 'aviso') : '0'}</td><td class="num">${v ? pastilla(v + ' · escalado', 'error') : '0'}</td><td class="num">${t}</td></tr>`).join('')}
    </tbody></table></div></div>
    <div data-panel="rec-sal" hidden><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Documento</th><th>Destinatario</th><th>Medio</th><th>Envío</th><th>Recepción / lectura</th><th>Constancia</th></tr></thead><tbody>
      ${[['LEG-CAR-0412-2026', 'Cliente Norte S.A.', 'Correo certificado electrónico', '20/11 15:44', 'Leído 20/11 16:02', 'Sellada · folio 012'], ['FIN-CAR-0388-2026', 'Administración Tributaria', 'Plataforma oficial', '26/11 09:10', 'Acuse 26/11 09:11', 'Sellada'], ['COM-CAR-0201-2026', 'Servicios Brillo S.A.', 'Correo', '27/11 14:20', 'Sin confirmación', 'Sellada (solo envío)']].map(([d, r, m, e, l, c]) => `<tr><td class="mono pequeno">${d}</td><td class="pequeno">${r}</td><td class="pequeno">${m}</td><td class="num pequeno">${e}</td><td class="pequeno">${l.startsWith('Sin') ? pastilla(l, 'aviso') : pastilla(l, 'ok')}</td><td class="pequeno">${c}</td></tr>`).join('')}
    </tbody></table></div><p class="pequeno tenue" style="margin-top:10px">La constancia de envío y de lectura se firma con el sello de la Empresa y se incorpora al índice del expediente.</p></div>
  </div>`,
  init() { $$('[data-asig] button').forEach(b => b.addEventListener('click', () => { const a = b.previousElementSibling.value; b.parentElement.innerHTML = pastilla('Asignado a ' + a, 'ok'); tostada(`Asignado a ${a}. La jefatura recibió la notificación con el plazo de respuesta.`, 'ok'); })); }
};

/* ─────────── DIGITALIZACIÓN ─────────── */
V.digitalizacion = {
  migas: 'Trabajo|Digitalización', hu: 'HU-CAP-004 · HU-CAP-005 · HU-IA-003',
  html: `
  ${cab('Digitalización con valor probatorio', 'Digitalización', 'Lotes con control de calidad, OCR por página y copia electrónica auténtica sellada. Se registra lote, operador y equipo; el original en papel queda referenciado.', ['HU-CAP-004', 'HU-CAP-005', 'HU-IA-003', 'HU-EXP-006'], `<button class="btn" type="button" id="btn-nuevo-lote"><i data-lucide="scan-line"></i>Nuevo lote</button>`)}
  <div class="rejilla r-principal">
    <div class="tarjeta">
      <div class="tarjeta-cab"><div><div class="fila-btn" style="gap:6px"><span class="mono tenue">LOTE-2026-0188</span>${pastilla('Control de calidad', 'aviso')}</div><h2 style="margin-top:6px">Contratos 2012 de Legal · caja 14</h2><p>Escáner EMP-ESC-02 · operadora Karla Méndez · 300 ppp · color · PDF/A-2b</p></div></div>
      <div class="rejilla r-5" style="gap:10px;margin-bottom:14px">
        ${[['1-12', 'ok', 'Correcta'], ['13', 'aviso', 'Inclinada · se corrigió'], ['14-30', 'ok', 'Correcta'], ['31', 'error', 'Ilegible · reprocesar'], ['32-64', 'ok', 'Correcta']].map(([p, c, t]) => `<div class="tarjeta plana" style="padding:.7rem;text-align:center"><div style="aspect-ratio:8.5/11;max-width:70px;margin:0 auto 6px;border-radius:4px;background:var(--papel);border:2px solid var(--${c === 'ok' ? 'borde' : c})"></div><b class="pequeno">Págs. ${p}</b><div class="pequeno" style="color:var(--${c === 'ok' ? 'texto-tenue' : c})">${t}</div></div>`).join('')}
      </div>
      <div class="proceso">
        <div><i data-lucide="circle-check" style="color:var(--ok)"></i>Resolución y formato conformes a la política de digitalización<span class="estado pastilla ok">300 ppp · PDF/A</span></div>
        <div><i data-lucide="circle-check" style="color:var(--ok)"></i>OCR en español por página<span class="estado pastilla ok">Promedio 96,1 %</span></div>
        <div><i data-lucide="circle-alert" style="color:var(--error)"></i>Página 31 bajo el umbral de legibilidad<span class="estado pastilla error">Reprocesar</span></div>
        <div><i data-lucide="clock" style="color:var(--aviso)"></i>Copia auténtica con sello y constancia del proceso<span class="estado pastilla aviso">Tras el control</span></div>
      </div>
      <div class="fila-btn" style="margin-top:14px"><button class="btn sec" type="button" data-toast="Página 31 enviada a reproceso" data-toast-tipo="aviso"><i data-lucide="rotate-ccw"></i>Reprocesar página 31</button><button class="btn" type="button" data-toast="Lote aprobado: 64 páginas selladas como copia auténtica, cifradas y almacenadas" data-toast-tipo="ok"><i data-lucide="stamp"></i>Aprobar y sellar</button></div>
    </div>
    <div class="pila">
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Lotes recientes</h2></div><div class="lista">
        ${[['LOTE-2026-0187', 'Facturas de proveedores · octubre', '412 págs. · sellado'], ['LOTE-2026-0186', 'Expedientes de personal 2010', '1.204 págs. · sellado'], ['LOTE-2026-0185', 'Actas de Junta Directiva 1999', '96 págs. · sellado']].map(([n, t, s]) => `<div><span class="ico-c ok"><i data-lucide="check"></i></span><div class="txt"><b>${t}</b><small class="mono">${n} · ${s}</small></div></div>`).join('')}
      </div></div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Original en papel</h2></div><dl class="dl"><dt>Ubicación</dt><dd>Archivo central · estante B-04 · caja 14</dd><dt>Referencia cruzada</dt><dd>EXP-LEG-2012-0031 (híbrido)</dd><dt>Sustitución de soporte</dt><dd>Permitida tras la aprobación del lote y el plazo de verificación</dd></dl></div>
    </div>
  </div>`,
  init() { $('#btn-nuevo-lote').addEventListener('click', () => dialogo({ titulo: 'Nuevo lote de digitalización', sub: 'Se registra operador, equipo y parámetros',
    cuerpo: `<div class="rejilla-campos"><label class="campo"><span>Serie destino <em>*</em></span><select><option>LEG-02 Contratos con clientes</option><option>FIN-01 Comprobantes contables</option></select></label><label class="campo"><span>Equipo</span><select><option>EMP-ESC-02</option><option>EMP-ESC-03</option></select></label><label class="campo"><span>Resolución</span><select><option>300 ppp</option><option>400 ppp</option></select></label><label class="campo"><span>Color</span><select><option>Color</option><option>Escala de grises</option></select></label></div><label class="interruptor">Generar copia auténtica sellada al aprobar<input type="checkbox" checked></label>`,
    pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Lote LOTE-2026-0189 abierto; empiece a escanear" data-toast-tipo="ok">Abrir lote</button>' })); }
};

/* ─────────── PRÉSTAMOS Y UBICACIONES ─────────── */
V.prestamos = {
  migas: 'Archivo|Préstamos y ubicaciones', hu: 'HU-EXP-009 · HU-TRA-005',
  html: `
  ${cab('Archivo de gestión y central · P-05', 'Préstamos y ubicaciones', 'Préstamos con plazo, devolución y cotejo contra el índice. Cada expediente, físico o electrónico, conserva su historial de ubicaciones.', ['HU-EXP-009', 'HU-TRA-005', 'HU-EXP-006', 'HU-ACC-009'], `<button class="btn" type="button" data-toast="Formulario de préstamo (simulado)"><i data-lucide="plus"></i>Nuevo préstamo</button>`)}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="book-open"></i>Préstamos vigentes</span><span class="val">23</span><small>17 electrónicos · 6 físicos</small></div>
    <div class="tarjeta kpi urgente"><span class="etq"><i data-lucide="timer"></i>Vencidos</span><span class="val">2</span><small>Escalados</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="list-checks"></i>Cotejos pendientes</span><span class="val">4</span><small>Al devolver</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="map-pin"></i>Unidades físicas</span><span class="val">8.412</span><small>En 3 depósitos</small></div>
  </div>
  <div class="tarjeta">
    <div class="tarjeta-cab">${pest('pre', [['vig', 'Préstamos'], ['ubi', 'Ubicaciones']])}</div>
    <div data-panel="pre-vig"><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Expediente</th><th>Solicitante</th><th>Soporte</th><th>Desde</th><th>Vence</th><th>Estado</th><th></th></tr></thead><tbody>
      ${[['EXP-LEG-2023-0007', 'Finanzas · Laura Pérez', 'Electrónico · solo visualizar', '18/11', '02/12', 'Vigente', 'info'], ['EXP-TH-2019-0044', 'Legal · Carlos Jiménez', 'Físico · caja 22', '04/11', '18/11', 'Vencido · escalado', 'error'], ['EXP-COM-2024-0102', 'Auditoría interna', 'Electrónico · solo lectura', '25/11', '15/12', 'Vigente', 'info'], ['EXP-LEG-2012-0031', 'Legal · Ana Vargas', 'Híbrido', '10/11', '24/11', 'Devuelto · cotejar', 'aviso']].map(([e, s, so, d, v, es, c]) => `<tr><td class="mono pequeno"><b>${e}</b></td><td class="pequeno">${s}</td><td class="pequeno">${so}</td><td class="num">${d}</td><td class="num">${v}</td><td>${pastilla(es, c)}</td><td>${es.includes('cotejar') ? '<button class="btn chico" type="button" data-cotejar>Cotejar</button>' : es.includes('Vencido') ? '<button class="btn sec chico" type="button" data-toast="Recordatorio enviado al solicitante y a su jefatura">Recordar</button>' : ''}</td></tr>`).join('')}
    </tbody></table></div><div id="cotejo-res"></div></div>
    <div data-panel="pre-ubi" hidden><div class="rejilla r-2">
      <div><div class="campo" style="margin-bottom:12px"><span><label for="ubi-exp">Expediente</label></span><input id="ubi-exp" class="mono" value="EXP-LEG-2012-0031"></div>
        <ol class="linea-tiempo">
          <li><b>Archivo central · depósito 1 · estante B-04 · caja 14</b><small>Desde 15/03/2018 · transferencia TR-2018-006</small></li>
          <li><b>Préstamo físico a Legal</b><small>10/11/2026 – 24/11/2026 · Ana Vargas</small></li>
          <li><b>Archivo de gestión · Legal · archivador 3</b><small>2012 – 2018</small></li>
        </ol></div>
      <div><h3 style="margin-bottom:8px">Parte electrónica</h3><dl class="dl"><dt>Proveedor</dt><dd>S3 · Glacier (archivo central)</dd><dt>Réplica</dt><dd>NAS corporativo</dd><dt>Recuperación</dt><dd>Hasta 12 h desde el nivel de archivo</dd><dt>Referencias cruzadas</dt><dd>64 páginas digitalizadas (LOTE-2026-0188)</dd></dl></div>
    </div></div>
  </div>`,
  init() { $$('[data-cotejar]').forEach(b => b.addEventListener('click', async () => { b.disabled = true; b.innerHTML = '<span class="giro"></span>'; await esperar(1000); $('#cotejo-res').innerHTML = `<div class="aviso-banda ok pequeno" style="margin-top:12px"><i data-lucide="list-checks"></i><div><b>Cotejo completo.</b> Los 22 folios coinciden con el índice y la caja física está completa. Préstamo cerrado.</div></div>`; b.parentElement.innerHTML = pastilla('Cerrado', 'ok'); iconos(); })); }
};

/* ─────────── MI PERFIL ─────────── */
V.perfil = {
  migas: 'Canales y servicios|Mi perfil', hu: 'HU-FIR-010 · HU-NOT-001 · HU-BUS-003',
  html: () => `
  ${cab('Preferencias personales', 'Mi perfil', 'Sus métodos de acceso, delegaciones de firma, notificaciones y búsquedas guardadas.', ['HU-FIR-010', 'HU-NOT-001', 'HU-BUS-003', 'HU-ACC-004'])}
  <div class="rejilla r-2">
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Delegación de firma y suplencias</h2><button class="btn sec chico" type="button" id="btn-delegar"><i data-lucide="user-check"></i>Nueva delegación</button></div>
      <div class="lista">
        <div><span class="ico-c"><i data-lucide="pen-tool"></i></span><div class="txt"><b>Laura Pérez firma por usted en Legal</b><small>Del 15/12/2026 al 05/01/2027 · vacaciones · vence sola · el documento indica «por delegación»</small></div>${pastilla('Programada', 'info')}</div>
        <div><span class="ico-c"><i data-lucide="pen-tool"></i></span><div class="txt"><b>Usted firma por Gerencia General</b><small>Contratos menores de US$100 000 · hasta 31/12/2026</small></div>${pastilla('Vigente', 'ok')}</div>
      </div></div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Notificaciones</h2></div>
      <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Tipo</th><th>En el sistema</th><th>Correo</th><th>Teams</th><th>Frecuencia</th></tr></thead><tbody>
        ${[['Documentos por firmar', 1, 1, 1, 'Inmediata'], ['Vencimientos de plazos', 1, 1, 0, 'Inmediata'], ['Devoluciones', 1, 1, 0, 'Inmediata'], ['Búsquedas guardadas', 1, 0, 0, 'Resumen diario'], ['Accesos temporales por vencer', 1, 1, 0, 'Un día antes']].map(([t, a, b, c, f]) => `<tr><td class="pequeno"><b>${t}</b></td>${[a, b, c].map((x, i) => `<td class="c"><input type="checkbox" ${x ? 'checked' : ''} aria-label="${t} por ${['sistema', 'correo', 'Teams'][i]}" style="accent-color:var(--azul)"></td>`).join('')}<td class="pequeno">${f}</td></tr>`).join('')}
      </tbody></table></div></div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Mis métodos de acceso</h2><button class="btn sec chico" type="button" data-toast="Registre la nueva passkey en su dispositivo (simulado)"><i data-lucide="plus"></i>Agregar passkey</button></div><div class="lista">
      <div><span class="ico-c ok"><i data-lucide="fingerprint"></i></span><div class="txt"><b>Passkey · Windows Hello</b><small>Laptop EMP-LT-0418 · registrada 02/03/2026</small></div></div>
      <div><span class="ico-c ok"><i data-lucide="smartphone"></i></span><div class="txt"><b>Microsoft Authenticator</b><small>iPhone · con coincidencia de número</small></div></div>
    </div><h3 style="margin:16px 0 8px">Sesiones abiertas</h3><div class="lista">
      <div><span class="ico-c"><i data-lucide="laptop"></i></span><div class="txt"><b>Esta sesión · Edge en EMP-LT-0418</b><small>San José · desde las 08:01</small></div></div>
      <div><span class="ico-c"><i data-lucide="smartphone"></i></span><div class="txt"><b>Aplicación móvil · iPhone</b><small>Ayer 18:22</small></div><button class="btn sec chico" type="button" data-toast="Sesión móvil cerrada" data-toast-tipo="ok">Cerrar</button></div>
    </div></div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Búsquedas guardadas y alertas</h2></div><div class="lista">
      <div><span class="ico-c"><i data-lucide="bell-ring"></i></span><div class="txt"><b>contratos de mantenimiento con penalidades</b><small>3 documentos nuevos esta semana · resumen diario</small></div><a class="btn sec chico" href="#buscar">Abrir</a></div>
      <div><span class="ico-c"><i data-lucide="bell-ring"></i></span><div class="txt"><b>serie:LEG-02 cliente:"Cliente Norte"</b><small>Sin novedades · inmediata</small></div><button class="btn fantasma chico" type="button" data-toast="Alerta eliminada">Quitar</button></div>
    </div></div>
  </div>`,
  init() { $('#btn-delegar').addEventListener('click', () => dialogo({ titulo: 'Nueva delegación de firma', sub: 'La delegación expira sola y queda en el documento y en la bitácora',
    cuerpo: `<div class="rejilla-campos"><label class="campo"><span>Delegar en <em>*</em></span><select><option>Laura Pérez Solano</option><option>Pablo Rojas Arias</option></select></label><label class="campo"><span>Alcance</span><select><option>Documentos del área Legal</option><option>Solo contratos</option></select></label><label class="campo"><span>Desde</span><input type="date" value="2026-12-15"></label><label class="campo"><span>Hasta <em>*</em></span><input type="date" value="2027-01-05"></label></div><label class="campo"><span>Motivo</span><input value="Vacaciones"></label>`,
    pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Delegación creada; se notificó a la persona delegada y a su jefatura" data-toast-tipo="ok">Delegar</button>' })); }
};

/* ─────────── SALUD DEL SERVICIO (observabilidad y minería de procesos) ─────────── */
V.operacion = {
  migas: 'Administración|Salud del servicio', hu: 'HU-INN-007 · HU-INN-006 · HU-IA-011',
  html: `
  ${cab('Observabilidad · objetivos de servicio', 'Salud del servicio', 'Métricas, trazas y registros centralizados. La telemetría nunca incluye contenido de documentos.', ['HU-INN-007', 'HU-INN-006', 'HU-IA-011', 'RNF-DIS-001', 'RNF-REN-001'])}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="activity"></i>Disponibilidad (30 d)</span><span class="val">99,96 %</span><small>Objetivo 99,5 %</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="file-text"></i>Visor p95</span><span class="val">1,8 s</span><small>Objetivo 3 s (20 MB)</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="search"></i>Búsqueda p95</span><span class="val">0,9 s</span><small>Objetivo 2 s · texto completo 3,1 s</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="pen-tool"></i>Firma p95</span><span class="val">8,7 s</span><small>Objetivo 10 s · la TSA tarda más hoy</small></div>
  </div>
  <div class="tarjeta" style="margin-bottom:16px">
    <div class="tarjeta-cab">${pest('ope', [['svc', 'Servicios'], ['proc', 'Minería de procesos'], ['cap', 'Capacidad']])}</div>
    <div data-panel="ope-svc"><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Componente</th><th>Estado</th><th>Latencia p95</th><th>Errores (1 h)</th><th>Cola</th></tr></thead><tbody>
      ${[['API', 'ok', '120 ms', '0,01 %', '—'], ['Motor de autorización', 'ok', '4 ms', '0 %', '—'], ['Servicio de cifrado (HSM)', 'ok', '9 ms', '0 %', '—'], ['Firma y TSA', 'aviso', '6,2 s', '0,4 %', '3 en reintento'], ['OCR e IA', 'ok', '3,9 s', '0 %', '42 páginas'], ['Bitácora', 'ok', '2 ms', '0 %', '0'], ['Trabajos programados', 'ok', '—', '0 %', 'Resello 1/12 02:00']].map(([n, e, l, er, c]) => `<tr><td><b>${n}</b></td><td>${pastilla(e === 'ok' ? 'Operando' : 'Degradado', e)}</td><td class="num">${l}</td><td class="num">${er}</td><td class="pequeno">${c}</td></tr>`).join('')}
    </tbody></table></div></div>
    <div data-panel="ope-proc" hidden>
      <p class="pequeno suave" style="margin-bottom:12px">Proceso real de «Contratos con clientes», reconstruido desde la bitácora (últimos 90 días, 214 trámites).</p>
      <div class="lienzo-flujo"><div class="flujo" style="min-width:820px">
        ${[['Elaboración', '1,9 d', 'ok'], ['Revisión legal', '3,4 d', 'aviso'], ['Visto bueno financiero', '1,1 d', 'ok'], ['Firmas', '2,8 d', 'aviso'], ['Archivo', '0,1 d', 'ok']].map(([t, d, c], i) => `${i ? '<span class="flecha"></span>' : ''}<div class="nodo"><b>${t}</b><small>Mediana ${d}</small>${pastilla(c === 'ok' ? 'En meta' : 'Cuello de botella', c)}</div>`).join('')}
      </div></div>
      <div class="aviso-banda aviso pequeno" style="margin-top:12px"><i data-lucide="repeat"></i><div><b>31 % de los trámites vuelve de «Revisión legal» a «Elaboración»</b> al menos una vez. La causa más frecuente en las observaciones es la cláusula de penalidades.</div></div>
    </div>
    <div data-panel="ope-cap" hidden><div class="rejilla r-2">
      <div><h3 style="margin-bottom:8px">Proyección de almacenamiento</h3>
        <svg viewBox="0 0 320 140" role="img" aria-label="Proyección: 43 TB hoy, 61 TB en 2027 y 84 TB en 2028" style="width:100%;height:auto"><g stroke="var(--borde-suave)"><line x1="30" y1="20" x2="310" y2="20"/><line x1="30" y1="65" x2="310" y2="65"/><line x1="30" y1="110" x2="310" y2="110"/></g><g fill="var(--texto-tenue)" font-size="9" text-anchor="end"><text x="24" y="23">90</text><text x="24" y="68">45</text><text x="24" y="113">0</text></g><polyline fill="none" stroke="var(--azul)" stroke-width="2.5" points="40,90 110,84 180,67"/><polyline fill="none" stroke="var(--oro)" stroke-width="2.5" stroke-dasharray="5 4" points="180,67 245,49 300,26"/><circle cx="180" cy="67" r="4" fill="var(--azul)"/><g fill="var(--texto-tenue)" font-size="9" text-anchor="middle"><text x="40" y="128">2024</text><text x="110" y="128">2025</text><text x="180" y="128">2026</text><text x="245" y="128">2027</text><text x="300" y="128">2028</text></g></svg>
        <p class="pequeno tenue">Supuestos visibles: crecimiento del 22 % anual por digitalización y facturación electrónica.</p></div>
      <div><h3 style="margin-bottom:8px">Recomendaciones</h3><div class="lista">
        <div><span class="ico-c"><i data-lucide="hard-drive"></i></span><div class="txt"><b>Ampliar el NAS antes de junio de 2027</b><small>Llegará al 85 % por la serie TH-02</small></div></div>
        <div><span class="ico-c"><i data-lucide="snowflake"></i></span><div class="txt"><b>Mover FIN-01 2023 a Glacier</b><small>Ahorro estimado del 38 % en esa serie</small></div></div>
      </div></div>
    </div></div>
  </div>`
};

/* ─────────── CAPACITACIÓN ─────────── */
V.capacitacion = {
  migas: 'Administración|Capacitación', hu: 'HU-ADM-004',
  html: `
  ${cab('Ambiente de capacitación · datos ficticios', 'Capacitación', 'Recorridos guiados por rol sobre un ambiente separado de producción, que se puede reiniciar. Se registra la inducción de cada persona.', ['HU-ADM-004', 'RNF-DOC-001'], `<button class="btn sec" type="button" data-toast="Ambiente de capacitación reiniciado con los datos de ejemplo" data-toast-tipo="ok"><i data-lucide="rotate-ccw"></i>Reiniciar ambiente</button>`)}
  <div class="rejilla r-3" style="margin-bottom:16px">
    ${[['file-plus-2', 'Registrar y clasificar', 'Colaboradores y Recepción · 15 min', 92], ['pen-tool', 'Firmar y contrafirmar', 'Jefaturas · 10 min', 78], ['package', 'Transferir al archivo central', 'Gestión documental · 20 min', 100], ['shield-half', 'Autorizar accesos y recertificar', 'Jefaturas · 12 min', 64], ['scroll-text', 'Investigar en la bitácora', 'Seguridad y Auditoría · 25 min', 100], ['database', 'Administrar almacenamiento', 'Plataforma · 30 min', 50]].map(([i, t, s, p]) => `<div class="tarjeta"><div class="espacio"><span class="ico-c"><i data-lucide="${i}"></i></span><span class="pequeno tenue">${p} % completado</span></div><h3 style="margin-top:10px">${t}</h3><p class="pequeno tenue">${s}</p><div class="barra ${p === 100 ? 'ok' : ''}" style="margin:10px 0"><span style="width:${p}%"></span></div><button class="btn sec chico" type="button" data-toast="Recorrido «${t}» iniciado en el ambiente de capacitación">Iniciar recorrido</button></div>`).join('')}
  </div>
  <div class="tarjeta"><div class="tarjeta-cab"><h2>Inducción por persona</h2>${pastilla('287 de 312 completas', 'ok')}</div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Persona</th><th>Rol</th><th>Recorridos</th><th>Completada</th></tr></thead><tbody>
      ${[['Pablo Rojas Arias', 'Colaborador productor', '0 de 2', 'Pendiente · ingresa el 02/12'], ['Ana Lucía Vargas', 'Colaboradora', '2 de 2', '05/03/2026'], ['Carlos Jiménez Mora', 'Jefatura', '3 de 4', 'En curso'], ['Juan García (invitado)', 'Auditor', '1 de 1', '24/11/2026']].map(([n, r, c, f]) => `<tr><td><b>${n}</b></td><td class="pequeno">${r}</td><td class="num">${c}</td><td>${/\d{4}$/.test(f) ? pastilla(f, 'ok') : pastilla(f, 'aviso')}</td></tr>`).join('')}
    </tbody></table></div></div>`
};

/* ─────────── PORTAL EXTERNO Y MÓVIL ─────────── */
V.portal = {
  migas: 'Canales y servicios|Portal externo y móvil', hu: 'HU-INN-001 · HU-INN-002 · HU-FIR-009',
  html: `
  ${cab('Canales digitales', 'Portal externo y aplicación móvil', 'Clientes y proveedores presentan documentos firmados y consultan su estado sin entrar al SGDI. El personal aprueba y firma desde el teléfono con la misma auditoría que en escritorio.', ['HU-INN-001', 'HU-INN-002', 'HU-INN-003', 'HU-FIR-009'])}
  <div class="rejilla" id="rejilla-portal" style="grid-template-columns:minmax(0,1.4fr) minmax(0,1fr)">
    <div class="tarjeta" style="padding:0;overflow:hidden">
      <div style="padding:.8rem 1.2rem;background:var(--niebla);border-bottom:1px solid var(--borde-suave);display:flex;gap:8px;align-items:center" class="pequeno tenue"><i data-lucide="globe"></i><span class="mono">portal.empresa.com/presentar</span></div>
      <div style="padding:1.4rem;display:grid;gap:14px">
        <div><span class="etiqueta">Portal de clientes y proveedores</span><h2 style="font-size:1.3rem;margin-top:4px">Presentar un documento a la Empresa</h2></div>
        <div class="rejilla-campos"><label class="campo"><span>Su organización</span><input value="Cliente Norte S.A." readonly></label><label class="campo"><span>Tipo de trámite <em>*</em></span><select><option>Respuesta a un contrato</option><option>Factura</option><option>Reclamo</option></select></label></div>
        <label class="campo"><span>Referencia</span><input value="EXP-LEG-2026-0042"></label>
        <div class="zona-carga" style="padding:1.2rem"><span class="ico-c"><i data-lucide="file-up"></i></span><div><b style="color:var(--texto)">Carta firmada.pdf</b> · 210 KB</div></div>
        <div class="aviso-banda ok pequeno"><i data-lucide="badge-check"></i><div>Firma digital válida de <b>María Rojas · Cliente Norte S.A.</b> verificada al recibir. Un documento con firma inválida se rechaza con el motivo.</div></div>
        <div class="fila-btn" style="justify-content:flex-end"><button class="btn" type="button" data-toast="Recibido. Acuse REC-2026-03322 con código EMP-CSV-9WQ2-41HT-7ZPA enviado al correo registrado" data-toast-tipo="ok"><i data-lucide="send"></i>Presentar</button></div>
        <h3>Mis trámites</h3>
        <div class="lista">
          <div><span class="ico-c"><i data-lucide="file-check-2"></i></span><div class="txt"><b>REC-2026-03318 · Propuesta de contrato</b><small>En revisión en Legal · respuesta estimada 08/12/2026</small></div>${pastilla('En trámite', 'info')}</div>
          <div><span class="ico-c ok"><i data-lucide="check"></i></span><div class="txt"><b>REC-2026-02910 · Factura FE-001-2210</b><small>Pagada el 14/11/2026</small></div>${pastilla('Concluido', 'ok')}</div>
        </div>
        <p class="pequeno tenue">Accesible según WCAG 2.2 AA. El portal solo ve el estado de los trámites propios; nunca el contenido interno.</p>
      </div>
    </div>
    <div style="display:grid;place-items:start center">
      <div style="width:290px;max-width:100%;border-radius:38px;padding:12px;background:var(--marino);box-shadow:var(--sombra-flot)">
        <div style="border-radius:28px;overflow:hidden;background:var(--niebla);min-height:540px;display:grid;align-content:start">
          <div style="padding:16px 16px 10px;background:var(--blanco);border-bottom:2px solid transparent;border-image:var(--marca) 1"><b style="font-size:.95rem">SGDI</b><div class="pequeno tenue">Por firmar · 4</div></div>
          <div style="padding:12px;display:grid;gap:10px">
            ${POR_FIRMAR.slice(0, 3).map(([t, n, , p, c]) => `<div class="tarjeta" style="padding:.8rem"><b class="pequeno">${t}</b><div class="mono pequeno tenue">${n}</div><div class="espacio" style="margin-top:8px">${pastilla(p, c)}<button class="btn chico" type="button" data-toast="Firma desde el móvil: se pidió Face ID y luego el componente de firma en la nube">Firmar</button></div></div>`).join('')}
            <div class="tarjeta" style="padding:.8rem"><b class="pequeno">Aprobar préstamo</b><div class="pequeno tenue">Finanzas pide EXP-LEG-2023-0007</div><div class="fila-btn" style="margin-top:8px"><button class="btn chico" type="button" data-toast="Préstamo aprobado desde el móvil · auditado" data-toast-tipo="ok">Aprobar</button><button class="btn sec chico" type="button">Rechazar</button></div></div>
          </div>
        </div>
      </div>
      <p class="pequeno tenue" style="text-align:center;margin-top:10px;max-width:290px">Aplicación web instalable (PWA) con notificaciones opcionales. La firma en la nube se activa cuando el servicio nacional esté disponible.</p>
    </div>
  </div>`
};

/* ─────────── Pestañas adicionales en pantallas existentes ─────────── */
const RET_EXTRA = `
  <div data-panel="ret-trd" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Tablas de retención por área</h2><p>Versionadas; cada versión registra su aprobación. Los cambios no afectan cómputos ya cerrados.</p></div><button class="btn sec chico" type="button" data-toast="Nueva versión en borrador para el área seleccionada">Nueva versión</button></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Área</th><th>Versión</th><th>Series</th><th>Aprobación</th><th>Vigente desde</th></tr></thead><tbody>
      ${[['Legal', 'v3', 6, 'Comité de Gestión Documental · sesión 03-2025'], ['Finanzas', 'v2', 9, 'Comité · sesión 01-2024 · validada por Legal'], ['Gerencia General', 'v3', 4, 'Comité · sesión 03-2025'], ['Talento Humano', 'v1', 5, 'Comité · sesión 02-2023'], ['Compras', 'v2 (borrador v3)', 7, 'v3 en revisión del comité']].map(([a, v, s, ap]) => `<tr><td><b>${a}</b></td><td class="mono">${v}</td><td class="num">${s}</td><td class="pequeno">${ap}</td><td class="pequeno">${v.includes('borrador') ? pastilla('Revisión', 'aviso') : '01/01/2025'}</td></tr>`).join('')}
    </tbody></table></div>
    <div class="aviso-banda info pequeno" style="margin-top:12px"><i data-lucide="landmark"></i><div>Con el perfil «Entidad pública», la aprobación pasa por la CISED y la CNSED y se adjunta la resolución.</div></div>
  </div>
  <div data-panel="ret-hold" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Congelamientos (legal hold)</h2><p>Prevalecen sobre cualquier plazo cumplido</p></div><button class="btn chico" type="button" id="btn-hold"><i data-lucide="lock"></i>Aplicar legal hold</button></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Caso</th><th>Alcance</th><th>Fundamento</th><th>Responsable</th><th>Desde</th><th></th></tr></thead><tbody id="holds">
      <tr><td class="mono pequeno"><b>HOLD-2026-004</b></td><td class="pequeno">Contratos · Distribuidora Este (31 expedientes)</td><td class="pequeno">Proceso judicial 21-000123-0180-CI</td><td class="pequeno">Legal · C. Jiménez</td><td class="num">12/03/2026</td><td><button class="btn sec chico" type="button" data-toast="Liberar requiere sentencia firme adjunta y aprobación del oficial de seguridad" data-toast-tipo="aviso">Liberar</button></td></tr>
      <tr><td class="mono pequeno"><b>HOLD-2026-005</b></td><td class="pequeno">FIN-01 2021-2022 completo</td><td class="pequeno">Fiscalización de la Administración Tributaria</td><td class="pequeno">Finanzas · L. Pérez</td><td class="num">02/09/2026</td><td><button class="btn sec chico" type="button" data-toast="Liberar requiere el cierre de la fiscalización adjunto" data-toast-tipo="aviso">Liberar</button></td></tr>
    </tbody></table></div>
  </div>
  <div data-panel="ret-val" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Valoración documental</h2><p>Documentos sin tabla aprobada no se pueden eliminar hasta valorarse</p></div></div>
    <ol class="pasos" style="margin-bottom:18px"><li class="hecho">Propuesta del área</li><li class="hecho">Revisión de Gestión Documental</li><li class="actual">Validación de Legal</li><li>Aprobación del comité</li><li>Incorporación a la tabla</li></ol>
    <dl class="dl"><dt>Expediente de valoración</dt><dd class="mono">VAL-2026-003</dd><dt>Objeto</dt><dd>Material de capacitación de Talento Humano (640 documentos)</dd><dt>Propuesta</dt><dd>Conservar 3 años en gestión y eliminar</dd><dt>Conservación</dt><dd>El expediente de valoración se conserva permanentemente</dd></dl>
  </div>`;

const INT_EXTRA = `
  <div data-panel="int-mig" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Migración del acervo existente</h2><p>Importación idempotente y reanudable, con mapeo de metadatos y reporte de rechazos</p></div><button class="btn sec chico" type="button" data-toast="Nuevo lote de migración (simulado)"><i data-lucide="plus"></i>Nuevo lote</button></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Lote</th><th>Origen</th><th>Mapeo</th><th>Progreso</th><th>Rechazos</th><th>Estado</th></tr></thead><tbody>
      ${[['MIG-A-001', '\\\\fs01\\Legal\\Contratos (unidad compartida)', 'Carpeta → serie LEG-02; año → fecha', 100, '12 · nombre sin fecha', 'Concluido', 'ok'], ['MIG-A-002', 'SharePoint · sitio Finanzas antiguo', 'Columnas → metadatos; tipo de contenido → tipo documental', 64, '41 · formato no admitido (.msg dañado)', 'En curso', 'info'], ['MIG-A-003', 'Sistema de contratos anterior (exportación CSV + PDF)', 'Por definir', 0, '—', 'Mapeo pendiente', 'aviso']].map(([l, o, m, p, r, e, c]) => `<tr><td class="mono pequeno"><b>${l}</b></td><td class="pequeno mono" style="overflow-wrap:anywhere">${o}</td><td class="pequeno">${m}</td><td style="min-width:120px"><div class="barra ${p === 100 ? 'ok' : ''}"><span style="width:${p}%"></span></div><span class="pequeno tenue">${p} %</span></td><td class="pequeno">${r}</td><td>${pastilla(e, c)}</td></tr>`).join('')}
    </tbody></table></div>
    <p class="pequeno tenue" style="margin-top:10px">Cada objeto migrado se valida, se convierte a PDF/A si corresponde, se cifra y se guarda según las reglas de ubicación. También se exporta e importa en METS+PREMIS, XML, CSV y PDF/A.</p>
  </div>`;

const ALM_EXTRA = `
  <div data-panel="alm-prot" hidden>
    <div class="rejilla r-2">
      <div class="tarjeta"><div class="tarjeta-cab"><div><h2>Prevención de fugas (DLP)</h2><p>Umbrales por nivel de confidencialidad</p></div></div>
        <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Control</th><th>Interno</th><th>Confidencial</th></tr></thead><tbody>
          <tr><td>Descargas por persona (10 min)</td><td class="num">50</td><td class="num">5</td></tr>
          <tr><td>Impresión</td><td>Permitida</td><td>Bloqueada salvo privilegio</td></tr>
          <tr><td>Compartir con externos</td><td>Con aprobación</td><td>Bloqueado</td></tr>
          <tr><td>Marca de agua</td><td>Al descargar</td><td>Siempre, también en pantalla</td></tr>
          <tr><td>Copiar y pegar en el visor</td><td>Permitido</td><td>Bloqueado</td></tr>
        </tbody></table></div></div>
      <div class="pila">
        <div class="tarjeta"><div class="tarjeta-cab"><h2>Cuarentena antimalware</h2>${pastilla('2 objetos', 'aviso')}</div><div class="lista">
          <div><span class="ico-c error"><i data-lucide="bug"></i></span><div class="txt"><b>factura_nov.pdf.exe</b><small>Recibido por correo 25/11 · troyano detectado · se conserva como evidencia, nunca se entrega</small></div></div>
          <div><span class="ico-c error"><i data-lucide="bug"></i></span><div class="txt"><b>Oferta_final.docm</b><small>Portal 22/11 · macro maliciosa · reportado al SIEM</small></div></div>
        </div><p class="pequeno tenue" style="margin-top:10px">Además del análisis al ingresar, el repositorio completo se vuelve a analizar cada semana con firmas actualizadas.</p></div>
        <div class="tarjeta"><div class="tarjeta-cab"><h2>Residencia de los datos</h2></div><dl class="dl"><dt>SharePoint Online</dt><dd>Región de datos aprobada en el contrato de Microsoft 365</dd><dt>Amazon S3</dt><dd>us-east-1 (principal) · región aprobada por Legal</dd><dt>NAS</dt><dd>Centro de datos propio · San José</dd><dt>Portabilidad</dt><dd>Exportación completa garantizada por contrato</dd></dl></div>
      </div>
    </div>
  </div>`;

/* Montaje de las pestañas adicionales */
V.retencion.html = V.retencion.html.replace('<div class="rejilla r-4"', `<div style="margin-bottom:16px">${pest('ret', [['disp', 'Disposición'], ['trd', 'Tablas de retención'], ['hold', 'Legal hold', 2], ['val', 'Valoración']])}</div><div data-panel="ret-disp"><div class="rejilla r-4"`) + '</div>' + RET_EXTRA;
const _initRet = V.retencion.init;
V.retencion.init = function () {
  _initRet();
  $('#btn-hold').addEventListener('click', () => dialogo({ titulo: 'Aplicar legal hold', sub: 'Congela la disposición de todo lo que abarque, aunque el plazo esté cumplido',
    cuerpo: `<label class="campo"><span>Alcance <em>*</em></span><input value="Expedientes LEG-02 de Cliente Sur S.A. (2019-2024)"></label><div class="rejilla-campos"><label class="campo"><span>Fundamento <em>*</em></span><input value="Reclamo arbitral CAM-2026-118"></label><label class="campo"><span>Vigencia</span><select><option>Hasta liberarlo con resolución</option><option>Fecha fija</option></select></label></div>`,
    pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="HOLD-2026-006 aplicado a 18 expedientes; se notificó a la gestora documental" data-toast-tipo="ok">Aplicar</button>' }));
};
V.integraciones.html = V.integraciones.html.replace('data-t="con">Conectores</button>', 'data-t="con">Conectores</button><button role="tab" type="button" aria-selected="false" data-t="mig">Migración del acervo</button>') + INT_EXTRA;
V.almacenamiento.html = V.almacenamiento.html.replace('data-t="salud">Salud y recuperación</button>', 'data-t="salud">Salud y recuperación</button><button role="tab" type="button" aria-selected="false" data-t="prot">Protección de datos</button>') + ALM_EXTRA;
