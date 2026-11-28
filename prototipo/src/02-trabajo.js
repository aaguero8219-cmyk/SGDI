/* ═════ Trabajo: inicio, captura, expediente, visor, búsqueda ═════ */

V.inicio = {
  migas: 'Trabajo|Inicio', hu: 'EP-14 · EP-15 · EP-17',
  html: () => {
    const d = ROLES[rol]; const f = fmtFecha.format(new Date());
    return `
  <div class="pagina-cab">
    <div>
      <div class="ceja">${f.charAt(0).toUpperCase() + f.slice(1)}</div>
      <h1>${rol === 'revision' ? saludo() + '. Este es el SGDI' : saludo() + ', ' + d.nombre.replace('Lic. ', '').split(' ')[0]}</h1>
      <p>Tiene 4 documentos por firmar y 3 trámites que vencen esta semana.</p>
      ${hu('HU-FLU-002', 'HU-FLU-004', 'HU-NOT-001', 'HU-REP-001')}
    </div>
    <div class="fila-btn"><a class="btn sec" href="#buscar"><i data-lucide="search"></i>Buscar</a><a class="btn" href="#captura"><i data-lucide="file-plus-2"></i>Registrar documento</a></div>
  </div>
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi urgente"><span class="etq"><i data-lucide="pen-tool"></i>Por firmar</span><span class="val">4</span><small>1 vence hoy</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="eye"></i>Por revisar</span><span class="val">7</span><small>2 de su área</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="undo-2"></i>Devueltos</span><span class="val">1</span><small>Con observaciones</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="circle-check"></i>Atendidos este mes</span><span class="val">38</span><small>Tiempo medio: 2,1 días hábiles</small></div>
  </div>
  <div class="rejilla r-principal">
    <div class="tarjeta">
      <div class="tarjeta-cab">${pest('band', [['firmar', 'Por firmar', 4], ['revisar', 'Por revisar', 3], ['devueltos', 'Devueltos', 1]])}
        <button class="btn sec chico" type="button" data-firma="lote"><i data-lucide="layers"></i>Firmar por lote</button></div>
      ${['firmar', 'revisar', 'devueltos'].map((k, i) => `<div data-panel="band-${k}" ${i ? 'hidden' : ''}><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Documento</th><th>Expediente</th><th>Plazo</th><th><span class="sr">Acción</span></th></tr></thead><tbody>${({
        firmar: POR_FIRMAR,
        revisar: [['Oferta de Cliente Sur S.A.', 'CSUR-OF-0334-2026', 'EXP-COM-2026-0045', 'En 1 día hábil', 'aviso'], ['Dictamen de riesgo crediticio', 'FIN-INF-0247-2026', 'EXP-FIN-2026-0043', 'En 3 días hábiles', ''], ['Requerimiento de la Administración Tributaria', 'DGT-0981-2026', 'Correspondencia', 'En 5 días hábiles', '']],
        devueltos: [['Memorando de penalidades', 'LEG-MEM-0240-2026', 'EXP-LEG-2026-0041', '«Ajustar la cláusula»', 'aviso']]
      })[k].map(([t, n, e, p, c]) => `<tr><td><div class="doc"><a href="#visor">${t}</a><small class="mono">${n}</small></div></td><td class="pequeno">${e}</td><td>${pastilla(p, c)}</td><td style="text-align:right">${k === 'firmar' ? '<button class="btn chico" type="button" data-firma="uno"><i data-lucide="pen-tool"></i>Firmar</button>' : '<a class="btn sec chico" href="#visor">Abrir</a>'}</td></tr>`).join('')}</tbody></table></div></div>`).join('')}
    </div>
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Alertas</h2><a class="pequeno" href="#" data-dlg="dlg-notif">Ver todas</a></div>
        <div class="lista">
          <div><span class="ico-c error"><i data-lucide="timer"></i></span><div class="txt"><b>Contrato LEG-CON-0188-2026 vence hoy</b><small>Plazo de firma fijado por el flujo de contratos</small></div></div>
          <div><span class="ico-c aviso"><i data-lucide="key-round"></i></span><div class="txt"><b>Su acceso temporal a Finanzas vence mañana</b><small>Solicite una prórroga si aún lo necesita</small></div></div>
          <div><span class="ico-c oro"><i data-lucide="stamp"></i></span><div class="txt"><b>Resello programado: 1.240 documentos</b><small>Sello de tiempo vence en menos de 90 días · 1/12, 02:00</small></div></div>
          <div><span class="ico-c"><i data-lucide="package"></i></span><div class="txt"><b>Su área debe transferir 2 series</b><small>Cumplieron el plazo en gestión según la tabla de retención v3</small></div></div>
        </div>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Producción de su área</h2><span class="pequeno tenue">Últimos 6 meses</span></div>
        <svg viewBox="0 0 300 110" role="img" aria-label="Documentos registrados por mes: junio 118, julio 132, agosto 126, setiembre 151, octubre 164, noviembre 142" style="width:100%;height:auto">
          <g stroke="var(--borde-suave)"><line x1="28" y1="10" x2="296" y2="10"/><line x1="28" y1="45" x2="296" y2="45"/><line x1="28" y1="80" x2="296" y2="80"/></g>
          <g fill="var(--texto-tenue)" font-size="9" text-anchor="end"><text x="22" y="13">180</text><text x="22" y="48">120</text><text x="22" y="83">60</text></g>
          <g fill="var(--azul)" fill-opacity=".8"><rect x="38" y="46" width="28" height="64" rx="4"/><rect x="82" y="38" width="28" height="72" rx="4"/><rect x="126" y="41.5" width="28" height="68.5" rx="4"/><rect x="170" y="27" width="28" height="83" rx="4"/><rect x="214" y="19.3" width="28" height="90.7" rx="4"/></g>
          <rect x="258" y="32" width="28" height="78" rx="4" fill="var(--oro)"/>
        </svg>
        <div class="fila-btn pequeno tenue" style="justify-content:space-between;padding-left:28px"><span>jun</span><span>jul</span><span>ago</span><span>set</span><span>oct</span><b style="color:var(--oro-texto)">nov 142</b></div>
      </div>
    </div>
  </div>`;
  }
};

V.captura = {
  migas: 'Trabajo|Registrar documento', hu: 'P-02 · EP-01 · EP-19 · EP-20',
  html: `
  ${cab('Producción y recepción · P-02', 'Registrar documento', 'Todos los canales asignan los mismos metadatos mínimos. El archivo se cifra en el servicio de captura antes de llegar a cualquier proveedor de almacenamiento.', ['HU-CAP-001…009', 'HU-IA-001', 'HU-IA-002', 'HU-IA-007', 'HU-IA-008', 'HU-SAL-001'])}
  <div class="rejilla r-principal">
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>1 · Canal de ingreso</h2></div>
        <div class="canales" id="canales">
          <button type="button" aria-pressed="false"><i data-lucide="upload"></i>Carga manual</button>
          <button type="button" aria-pressed="false"><i data-lucide="file-pen-line"></i>Plantilla</button>
          <button type="button" aria-pressed="false"><i data-lucide="scan-line"></i>Digitalización</button>
          <button type="button" aria-pressed="true"><i data-lucide="mail"></i>Correo (Outlook)</button>
          <button type="button" aria-pressed="false"><i data-lucide="inbox"></i>Recepción</button>
          <button type="button" aria-pressed="false"><i data-lucide="plug"></i>API / ERP</button>
        </div>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>2 · Archivo</h2><span class="pequeno tenue">PDF, DOCX, XLSX, imágenes, correos · hasta 500 MB</span></div>
        <div class="zona-carga" id="zona-carga">
          <span class="ico-c"><i data-lucide="cloud-upload"></i></span>
          <div><b style="color:var(--texto)">Arrastre los archivos aquí</b><br>o</div>
          <div class="fila-btn" style="justify-content:center">
            <label class="btn sec chico" for="archivo-input"><i data-lucide="folder-open"></i>Elegir archivos</label>
            <input id="archivo-input" type="file" multiple hidden>
            <button class="btn chico" type="button" id="btn-ejemplo"><i data-lucide="mail"></i>Usar el correo de ejemplo</button>
          </div>
        </div>
        <div id="archivo-estado" hidden style="margin-top:14px">
          <div class="lista" style="margin-bottom:12px"><div><span class="ico-c"><i data-lucide="file-text"></i></span><div class="txt"><b id="archivo-nombre">CNORTE-LEG-1187-2026 Propuesta de contrato.pdf</b><small id="archivo-detalle">2,4 MB · recibido de legal@clientenorte.com · 28/11/2026 08:14</small></div></div></div>
          <div class="proceso" id="proceso"></div>
          <div id="duplicado" hidden style="margin-top:12px"><div class="aviso-banda aviso"><i data-lucide="copy"></i><div style="display:grid;gap:8px"><div><b>Posible casi duplicado (similitud 0,91)</b> con <a href="#visor">REC-2026-03290</a>, registrado el 25/11/2026.</div><div class="fila-btn"><button class="btn chico" type="button" data-dup="Se registrará como documento independiente.">Registrar de todos modos</button><button class="btn sec chico" type="button" data-dup="Se vinculará como nueva versión de REC-2026-03290.">Vincular como versión</button><button class="btn fantasma chico" type="button" data-dup="Captura descartada.">Descartar</button></div></div></div></div>
        </div>
      </div>
      <div class="tarjeta" id="tarjeta-metadatos">
        <div class="tarjeta-cab"><div><h2>3 · Metadatos</h2><p>Los campos <span class="origen ia">IA</span> se extrajeron automáticamente: valide cada uno. Los <span class="origen auto">Auto</span> no son editables.</p></div></div>
        <div class="rejilla-campos">
          <label class="campo"><span>Consecutivo <span class="origen auto">Auto</span></span><input readonly value="REC-2026-03318" class="mono"></label>
          <label class="campo"><span>Fecha y hora <span class="origen auto">Auto</span></span><input readonly value="28/11/2026 08:14:52"></label>
          <label class="campo"><span>Área productora <span class="origen auto">Auto</span></span><input readonly value="Legal"></label>
          <label class="campo"><span>Hash SHA-256 <span class="origen auto">Auto</span></span><input readonly id="campo-hash" value="—" class="mono"></label>
        </div>
        <div class="rejilla-campos" style="margin-top:14px">
          ${[['m-asunto', 'Asunto', true, 96, 'Propuesta de contrato marco de servicios de mantenimiento 2027-2029', 1], ['m-rem', 'Remitente', true, 98, 'Cliente Norte S.A. · Departamento Legal'], ['m-num', 'N.° de documento', false, 99, 'CNORTE-LEG-1187-2026'], ['m-fecha', 'Fecha del documento', true, 71, '2026-11-24'], ['m-monto', 'Monto del contrato', false, 94, 'US$ 486 500,00']].map(([id, n, ob, c, v, ancho]) => `<div class="campo" ${ancho ? 'style="grid-column:1/-1"' : ''}><span><label for="${id}">${n}</label>${ob ? ' <em>*</em>' : ''} <span class="origen ia">IA · ${c} %</span> <button class="check-ia" type="button" aria-pressed="false" data-ia-check ${ob ? 'data-ob' : ''}><i data-lucide="check"></i>Validar</button></span><input id="${id}" ${id === 'm-fecha' ? 'type="date"' : ''} value="${v}">${c < 80 ? '<span class="ayuda" style="color:var(--aviso)">Confianza bajo el umbral (80 %): revise contra el documento.</span>' : ''}</div>`).join('')}
        </div>
      </div>
    </div>
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Clasificación</h2><p>Obligatoria antes de formalizar</p></div>${pastilla('Sugerencia de IA', 'ia', 'sparkles')}</div>
        <div class="sugerencia" id="sugerencia">
          <div class="ruta"><span class="mono tenue">LEG-02</span> Contratos con clientes <i data-lucide="chevron-right"></i> Propuesta de contrato</div>
          <div class="confianza">Confianza <div class="barra"><span style="width:93%"></span></div><b class="num">93 %</b></div>
          <p class="pequeno suave">Coincide con 214 documentos clasificados en esta serie. Modelo: clasificador-documental 2.3.</p>
          <div class="fila-btn"><button class="btn chico" type="button" id="btn-confirmar-clase"><i data-lucide="check"></i>Confirmar</button><button class="btn sec chico" type="button" id="btn-cambiar-clase">Elegir otra serie</button></div>
        </div>
        <label class="campo" id="clase-manual" hidden style="margin-top:12px"><span>Serie y tipo documental <em>*</em></span>
          <select id="sel-clase"><option value="">Seleccione…</option><option>LEG-02 · Contratos con clientes › Propuesta</option><option>GG-01 · Correspondencia › Carta recibida</option><option>COM-03 · Compras › Oferta de proveedor</option></select></label>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Confidencialidad</h2></div>
        <div style="display:grid;gap:10px">
          <div class="espacio"><span class="pequeno tenue">Heredado de la serie LEG-02</span><span class="pastilla" id="nivel-actual">Interno</span></div>
          <div class="aviso-banda ia pequeno"><i data-lucide="user-round-search"></i><div><b>Datos sensibles detectados:</b> 3 números de identificación, 1 cuenta bancaria. Se sugiere <b>Confidencial</b> (Ley 8968). La IA solo puede subir el nivel, nunca bajarlo.<div class="fila-btn" style="margin-top:8px"><button class="btn chico" type="button" id="btn-elevar">Aplicar Confidencial</button></div></div></div>
        </div>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><div><h2>Dónde se guardará</h2><p>Lo decide la política de almacenamiento, no la persona</p></div></div>
        <div class="lista" id="destino">
          <div><span class="ico-c"><i data-lucide="cloud"></i></span><div class="txt"><b>SharePoint Online · SGDI-Legal</b><small>Regla ALM-03 «Interno» · ruta opaca · cifrado AES-256-GCM antes de subir</small></div></div>
          <div><span class="ico-c"><i data-lucide="copy"></i></span><div class="txt"><b>Réplica: Amazon S3 · sgdi-replica-us-east-1</b><small>Object Lock modo cumplimiento · 10 años</small></div></div>
        </div>
      </div>
      <div class="tarjeta" style="display:grid;gap:12px">
        <div class="aviso-banda info pequeno" id="formalizar-ayuda"><i data-lucide="info"></i><div>Para registrar: cargue el archivo, confirme la clasificación y valide los campos obligatorios.</div></div>
        <div class="fila-btn" style="justify-content:flex-end"><button class="btn sec" type="button" data-toast="Borrador guardado y cifrado · versión 0.1">Guardar borrador</button><button class="btn" type="button" id="btn-registrar" disabled><i data-lucide="stamp"></i>Registrar y emitir acuse</button></div>
      </div>
    </div>
  </div>`,
  init() {
    let cargado = false, claseOk = false;
    $$('#canales button').forEach(b => b.addEventListener('click', () => $$('#canales button').forEach(x => x.setAttribute('aria-pressed', x === b))));
    const zona = $('#zona-carga');
    ['dragenter', 'dragover'].forEach(ev => zona.addEventListener(ev, e => { e.preventDefault(); zona.classList.add('encima'); }));
    ['dragleave', 'drop'].forEach(ev => zona.addEventListener(ev, e => { e.preventDefault(); zona.classList.remove('encima'); }));
    zona.addEventListener('drop', e => { const f = e.dataTransfer.files[0]; procesar(f); });
    $('#archivo-input').addEventListener('change', e => procesar(e.target.files[0]));
    $('#btn-ejemplo').addEventListener('click', () => procesar(null));
    async function procesar(f) {
      $('#archivo-estado').hidden = false;
      if (f) { $('#archivo-nombre').textContent = f.name; $('#archivo-detalle').textContent = (f.size / 1048576).toFixed(1).replace('.', ',') + ' MB · carga manual · ' + fmtHora.format(new Date()); }
      const pasos = [['shield-check', 'Análisis antimalware (cuarentena si hay hallazgos)', 'Limpio'], ['hash', 'Hash SHA-256 del contenido', '7f3a…c41e'], ['file-check-2', 'Conversión a PDF/A-2b', 'Válido · original vinculado'], ['scan-text', 'OCR en español', 'Confianza 97,4 %'], ['lock-keyhole', 'Cifrado AES-256-GCM con clave única (DEK)', 'DEK envuelta por kek-interno-v3'], ['cloud-upload', 'Guardado en SharePoint Online + réplica S3', 'Verificado'], ['copy', 'Detección de duplicados', '1 coincidencia']];
      const cont = $('#proceso'); cont.innerHTML = ''; $('#duplicado').hidden = true;
      for (const [i, [ic, t, r]] of pasos.entries()) {
        const d = document.createElement('div');
        d.innerHTML = `<span class="giro"></span>${t}<span class="estado pastilla">…</span>`;
        cont.appendChild(d); await esperar(360);
        const av = i === pasos.length - 1;
        d.innerHTML = `<i data-lucide="${ic}" style="color:var(--${av ? 'aviso' : 'ok'})"></i>${t}<span class="estado pastilla ${av ? 'aviso' : 'ok'}">${r}</span>`;
        if (i === 1) $('#campo-hash').value = '7f3a9d0c…e02bc41e';
        iconos();
      }
      $('#duplicado').hidden = false; cargado = true; revisar();
    }
    $$('[data-dup]').forEach(b => b.addEventListener('click', () => { $('#duplicado').hidden = true; tostada(b.dataset.dup); }));
    $$('[data-ia-check]').forEach(b => b.addEventListener('click', () => { const v = b.getAttribute('aria-pressed') !== 'true'; b.setAttribute('aria-pressed', v); b.innerHTML = v ? '<i data-lucide="check-check"></i>Validado' : '<i data-lucide="check"></i>Validar'; revisar(); }));
    $('#btn-confirmar-clase').addEventListener('click', () => { claseOk = true; $('#sugerencia').innerHTML = `<div class="ruta"><i data-lucide="circle-check" style="color:var(--ok);width:16px;height:16px"></i><span class="mono tenue">LEG-02</span> Contratos con clientes <i data-lucide="chevron-right"></i> Propuesta de contrato</div><span class="pequeno"><span class="origen ia">IA validada por persona</span> · modelo 2.3 · confianza 93 %</span>`; revisar(); });
    $('#btn-cambiar-clase').addEventListener('click', () => { $('#clase-manual').hidden = false; $('#sel-clase').focus(); });
    $('#sel-clase').addEventListener('change', e => { claseOk = !!e.target.value; revisar(); });
    $('#btn-elevar').addEventListener('click', e => {
      $('#nivel-actual').textContent = 'Confidencial'; $('#nivel-actual').className = 'pastilla error'; e.target.disabled = true;
      $('#destino').innerHTML = `<div><span class="ico-c"><i data-lucide="server"></i></span><div class="txt"><b>NAS corporativo · NAS-SJO-01 (on-premise)</b><small>Regla ALM-01 «Confidencial» · SMB 3.1.1 cifrado · DEK envuelta por kek-confidencial-v2 en HSM</small></div></div><div><span class="ico-c"><i data-lucide="copy"></i></span><div class="txt"><b>Réplica: Amazon S3 · sgdi-confidencial (Object Lock)</b><small>Cifrado de cliente + SSE-KMS · nunca en SharePoint</small></div></div>`;
      iconos(); tostada('Nivel elevado a Confidencial. Cambió el destino de almacenamiento según la regla ALM-01.', 'ok');
    });
    function revisar() {
      const faltan = $$('[data-ia-check][data-ob]').filter(b => b.getAttribute('aria-pressed') !== 'true').length;
      const ok = cargado && claseOk && faltan === 0;
      $('#btn-registrar').disabled = !ok;
      const m = []; if (!cargado) m.push('cargue el archivo'); if (!claseOk) m.push('confirme la clasificación'); if (faltan) m.push(`valide ${faltan} campo${faltan > 1 ? 's' : ''} obligatorio${faltan > 1 ? 's' : ''}`);
      $('#formalizar-ayuda').className = 'aviso-banda pequeno ' + (ok ? 'ok' : 'info');
      $('#formalizar-ayuda').innerHTML = ok ? '<i data-lucide="circle-check"></i><div>Todo listo. Al registrar se asigna el consecutivo y se emite el acuse con código de verificación.</div>' : `<i data-lucide="info"></i><div>Para registrar: ${m.join(', ')}.</div>`;
      iconos();
    }
    $('#btn-registrar').addEventListener('click', () => dialogo({
      titulo: 'Documento registrado', sub: 'Se envió el acuse de recibo a legal@clientenorte.com',
      cuerpo: `<div class="acta"><h4>ACUSE DE RECIBO · REC-2026-03318</h4><dl class="dl"><dt>Recibido</dt><dd>28/11/2026 08:14:52</dd><dt>Presentante</dt><dd>Cliente Norte S.A.</dd><dt>Documento</dt><dd>CNORTE-LEG-1187-2026 · 1 archivo · 2,4 MB</dd><dt>Asignado a</dt><dd>Legal · respuesta en 10 días hábiles</dd><dt>Código de verificación</dt><dd class="mono">EMP-CSV-3RTW-88KD-0PQE</dd></dl><p class="pequeno tenue">Sellado con el sello electrónico de la Empresa.</p></div>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Registrar otro</button><a class="btn" href="#expediente" data-cerrar>Ir al expediente</a>'
    }));
  }
};

V.expediente = {
  migas: 'Trabajo|Expedientes|EXP-LEG-2026-0042', hu: 'P-03 · EP-03',
  html: `
  <div class="tarjeta" style="margin-bottom:16px">
    <div class="exp-cab">
      <div>
        <div class="fila-btn" style="gap:6px"><span class="mono tenue">EXP-LEG-2026-0042</span>${pastilla('En trámite', 'info', 'loader')}${pastilla('Interno')}${pastilla('Índice íntegro', 'ok', 'shield-check')}${pastilla('Cifrado', '', 'lock')}</div>
        <h1 style="margin-top:8px">Contrato marco de servicios · Cliente Norte S.A.</h1>
        <div class="exp-meta"><span>Serie <b>LEG-02 Contratos con clientes</b></span><span>Custodia <b>Legal</b></span><span>Abierto <b>14/08/2026</b></span><span>Folios <b class="num">14</b></span><span>Código <b class="mono">EMP-LEG-02-2026-0042</b></span></div>
        ${hu('HU-EXP-001…009', 'HU-VIS-003', 'HU-RET-002', 'HU-CLA-005')}
      </div>
      <div class="fila-btn">
        <button class="btn sec" type="button" id="btn-verificar-indice"><i data-lucide="shield-check"></i>Verificar integridad</button>
        <button class="btn sec" type="button" id="btn-copia"><i data-lucide="copy-check"></i>Copia auténtica</button>
        <button class="btn sec" type="button" data-toast="Paquete METS generado y validado contra el perfil de la Empresa v1.2"><i data-lucide="package"></i>Exportar METS</button>
        <button class="btn" type="button" id="btn-cerrar-exp"><i data-lucide="lock"></i>Cerrar expediente</button>
      </div>
    </div>
    <ol class="pasos" style="margin-top:22px" aria-label="Ciclo de vida del expediente">
      <li class="hecho">Apertura<small class="tenue" style="font-weight:500">14/08 · índice firmado</small></li>
      <li class="actual">En trámite<small class="tenue" style="font-weight:500">Remisión firmada 20/11</small></li>
      <li>Cerrado<small class="tenue" style="font-weight:500">Índice final firmado</small></li>
      <li>Archivo de gestión<small class="tenue" style="font-weight:500">5 años desde vencimiento</small></li>
      <li>Archivo central<small class="tenue" style="font-weight:500">5 años · eliminación</small></li>
    </ol>
  </div>
  <div class="rejilla r-principal">
    <div class="tarjeta">
      <div class="tarjeta-cab">${pest('exp', [['indice', 'Índice electrónico'], ['tiempo', 'Línea de tiempo'], ['rel', 'Relacionados'], ['prest', 'Préstamos']])}<span class="pequeno tenue">Versión firmada 3 · XAdES · sello de la Empresa</span></div>
      <div data-panel="exp-indice">
        <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Folio</th><th>Documento</th><th>Incorporado</th><th>SHA-256</th><th>Firmas</th><th></th></tr></thead><tbody>
          ${[['001', 'Propuesta de contrato', 'Propuesta · CNORTE-LEG-0921-2026', '14/08/2026', 'a91c…07be', pastilla('1 válida', 'ok')],
             ['002', 'Acta de aprobación del cliente', 'Acta · Junta Directiva Cliente Norte', '14/08/2026', '33f0…9a12', pastilla('2 válidas', 'ok')],
             ['003', 'Copia de cédula jurídica', 'Desglosado 02/09/2026 · autorizó C. Jiménez · duplicado del folio 002', '16/08/2026', 'e7d2…44c0', pastilla('Desglose', 'aviso'), 1],
             ['004', 'Análisis de riesgo del cliente', 'Informe · FIN-INF-0233-2026', '03/09/2026', '5b8e…d1f3', pastilla('2 válidas', 'ok')],
             ['012', 'Carta de observaciones al cliente', 'Carta · LEG-CAR-0412-2026', '20/11/2026', '7f3a…c41e', pastilla('1 + contrafirma', 'ok')],
             ['013', 'Respuesta del cliente', 'Carta recibida · CNORTE-LEG-1103-2026', '25/11/2026', '0c4d…8e21', pastilla('1 indeterminada', 'aviso')],
             ['014', 'Contrato marco de servicios', 'Contrato · LEG-CON-0188-2026', '26/11/2026', '9e11…b7a0', pastilla('Pendiente de firma', 'info')]
            ].map(([f, t, s, d, h, p, des]) => `<tr ${des ? 'class="desglosado"' : ''}><td><span class="folio-n">${f}</span></td><td><div class="doc">${des ? `<span>${t}</span>` : `<a href="#visor">${t}</a>`}<small>${s}</small></div></td><td class="num">${d}</td><td><span class="hash">${h}</span></td><td>${p}</td><td>${des ? '' : `<a class="btn fantasma chico" href="#visor" aria-label="Ver folio ${f}"><i data-lucide="eye"></i></a>`}</td></tr>`).join('')}
        </tbody></table></div>
        <p class="pequeno tenue" style="margin-top:10px">Se muestran 7 de 14 folios; los demás están fuera de sus privilegios y no se revela su título. El foliado nunca se renumera.</p>
      </div>
      <div data-panel="exp-tiempo" hidden><ol class="linea-tiempo">
        <li class="firma"><b>Índice firmado · hito de remisión (versión 3)</b><small>20/11/2026 15:42 · sello electrónico de la Empresa · XAdES-T</small></li>
        <li><b>Folio 012 incorporado</b><small>20/11/2026 15:40 · Carlos Jiménez Mora</small></li>
        <li class="firma"><b>Contrafirma de Gerencia General sobre el folio 012</b><small>20/11/2026 15:38 · leyenda «Visto bueno»</small></li>
        <li><b>Préstamo a Finanzas</b><small>18/11/2026 · 10 días hábiles · devuelto 24/11</small></li>
        <li><b>Folio 003 desglosado</b><small>02/09/2026 · autorizado · queda asentado en el índice</small></li>
        <li class="firma"><b>Índice firmado · apertura (versión 1)</b><small>14/08/2026 09:12</small></li>
      </ol></div>
      <div data-panel="exp-rel" hidden><div class="lista">
        <div><span class="ico-c"><i data-lucide="link-2"></i></span><div class="txt"><b>EXP-LEG-2023-0007 · Antecedente</b><small>Contrato anterior con el mismo cliente · archivo central</small></div></div>
        <div><span class="ico-c"><i data-lucide="link-2"></i></span><div class="txt"><b>EXP-COM-2026-0118 · Referencia</b><small>Compra asociada · comparte el folio 004 sin duplicar el objeto ni su clave</small></div></div>
      </div></div>
      <div data-panel="exp-prest" hidden><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Solicitante</th><th>Alcance</th><th>Desde</th><th>Vence</th><th>Estado</th></tr></thead><tbody>
        <tr><td>Finanzas · Laura Pérez</td><td>Folios 001-004, solo visualizar</td><td>18/11/2026</td><td>02/12/2026</td><td>${pastilla('Devuelto', 'ok')}</td></tr>
        <tr><td>Auditoría interna</td><td>Expediente completo, solo lectura</td><td>25/11/2026</td><td>15/12/2026</td><td>${pastilla('Vigente', 'info')}</td></tr>
      </tbody></table></div></div>
    </div>
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Retención</h2>${pastilla('TRD v3 aprobada', 'oro')}</div>
        <dl class="dl"><dt>Disparador</dt><dd>Vencimiento del contrato</dd><dt>En gestión</dt><dd>5 años</dd><dt>En archivo central</dt><dd>5 años</dd><dt>Disposición final</dt><dd>Eliminación con acta</dd><dt>Fundamento</dt><dd>Prescripción civil y comercial</dd><dt>Legal hold</dt><dd>Ninguno</dd></dl>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Protección</h2></div>
        <dl class="dl"><dt>Almacenamiento</dt><dd>SharePoint Online · SGDI-Legal</dd><dt>Réplica</dt><dd>S3 · Object Lock</dd><dt>Cifrado</dt><dd>AES-256-GCM · 31 DEK (una por versión)</dd><dt>Clave maestra</dt><dd class="mono">kek-interno-v3</dd></dl>
      </div>
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Resumen</h2>${pastilla('IA', 'ia', 'sparkles')}</div>
        <p class="pequeno suave">Cliente Norte S.A. propone un contrato marco de mantenimiento por US$486 500 a tres años. El análisis de riesgo es favorable <sup><a href="#visor">[4]</a></sup>. Legal observó la cláusula de penalidades <sup><a href="#visor">[12]</a></sup> y el cliente la aceptó parcialmente <sup><a href="#visor">[13]</a></sup>.</p>
        <p class="pequeno tenue" style="margin-top:8px">Generado por IA. Puede contener imprecisiones; no forma parte del expediente.</p>
      </div>
    </div>
  </div>`,
  init() {
    $('#btn-verificar-indice').addEventListener('click', async e => {
      const b = e.currentTarget; b.disabled = true; b.innerHTML = '<span class="giro"></span>Descifrando y recalculando…';
      await esperar(1300); b.disabled = false; b.innerHTML = '<i data-lucide="shield-check"></i>Verificar integridad'; iconos();
      tostada('Índice íntegro: los 14 folios coinciden con su hash y la firma del índice es válida.', 'ok');
    });
    $('#btn-copia').addEventListener('click', () => dialogo({ titulo: 'Copia auténtica', sub: 'Incluye documentos, índice firmado y constancia de correspondencia sellada',
      cuerpo: `<div class="seg" data-libre><button type="button" aria-pressed="true">Total</button><button type="button" aria-pressed="false">Parcial (elegir folios)</button></div><label class="campo"><span>Destinatario <em>*</em></span><input value="Juzgado Civil · expediente 26-001234-0180-CI"></label><label class="campo"><span>Fundamento</span><input value="Requerimiento judicial del 25/11/2026"></label><label class="interruptor">Aplicar marca de agua con el destinatario<input type="checkbox" checked></label>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Copia auténtica generada; auditada con destinatario y alcance" data-toast-tipo="ok">Generar copia</button>' }));
    $('#btn-cerrar-exp').addEventListener('click', () => dialogo({ titulo: 'Cerrar EXP-LEG-2026-0042', sub: 'Después del cierre no se pueden incorporar documentos, salvo reapertura formal',
      cuerpo: `<div class="aviso-banda aviso pequeno"><i data-lucide="triangle-alert"></i><div>El folio 014 tiene una firma pendiente. Al cerrar se firma la versión final del índice y empieza el cómputo de retención.</div></div><label class="campo"><span>Motivo del cierre <em>*</em></span><textarea>Contrato firmado por ambas partes.</textarea></label>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="No se cerró: el folio 014 tiene una firma pendiente" data-toast-tipo="aviso">Cerrar y firmar índice final</button>' }));
  }
};

V.visor = {
  migas: 'Trabajo|Visor|LEG-CAR-0412-2026', hu: 'EP-07 · EP-05 · EP-20',
  html: () => `
  ${cab('Folio 012 · EXP-LEG-2026-0042', 'Carta de observaciones al cliente', '', ['HU-VIS-001…006', 'HU-FIR-006', 'HU-CON-004', 'HU-PRE-004', 'HU-SAL-006'], `<span class="pastilla">Su privilegio: ver metadatos, visualizar, anotar</span><button class="btn" type="button" data-firma="uno"><i data-lucide="pen-tool"></i>Firmar</button>`)}
  <div class="visor">
    <div class="miniaturas" aria-label="Páginas">
      <button type="button" aria-current="true" aria-label="Página 1"><span></span><span></span><span></span><span></span><span></span><span></span></button><small>1</small>
      <button type="button" aria-label="Página 2"><span></span><span></span><span></span><span></span></button><small>2</small>
    </div>
    <div style="min-width:0">
      <div class="barra-visor" role="toolbar" aria-label="Herramientas del visor">
        <button class="btn-icono" type="button" aria-label="Alejar" id="zoom-menos"><i data-lucide="zoom-out"></i></button>
        <span class="pequeno num" id="zoom-val" style="min-width:42px;text-align:center">100 %</span>
        <button class="btn-icono" type="button" aria-label="Acercar" id="zoom-mas"><i data-lucide="zoom-in"></i></button>
        <button class="btn-icono" type="button" aria-label="Girar" id="rotar"><i data-lucide="rotate-cw"></i></button>
        <span class="sep"></span>
        <button class="btn-icono" type="button" aria-label="Mostrar anotaciones" aria-pressed="false" id="btn-anotar"><i data-lucide="sticky-note"></i></button>
        <button class="btn-icono" type="button" aria-label="Descargar: no disponible con su privilegio" id="btn-descargar"><i data-lucide="download"></i></button>
        <button class="btn-icono" type="button" aria-label="Imprimir: no disponible con su privilegio" disabled title="Su privilegio no incluye imprimir"><i data-lucide="printer"></i></button>
        <span class="pastilla" style="margin-left:auto"><i data-lucide="droplet"></i>Marca de agua · transmisión segura</span>
      </div>
      <div class="lienzo">
        <article class="pagina" id="pagina" aria-label="Página 1 de la carta LEG-CAR-0412-2026">
          <div class="marca-agua" aria-hidden="true">${Array.from({ length: 24 }, () => `<span>${ROLES[rol].nombre} · ${new Intl.DateTimeFormat('es-CR', { dateStyle: 'short', timeStyle: 'short' }).format(new Date())} · INTERNO</span>`).join('')}</div>
          <div class="membrete"><div><b>EMPRESA</b><small>Área Legal</small></div><span class="franja"></span></div>
          <div class="ref"><span>LEG-CAR-0412-2026</span><span>San José, 20 de noviembre de 2026</span></div>
          <p>Señores<br><b>Departamento Legal</b><br>Cliente Norte S.A.</p>
          <p><b>Asunto:</b> Observaciones a la propuesta de contrato marco de servicios</p>
          <p>Estimados señores:</p>
          <p>En atención a su documento CNORTE-LEG-0921-2026, les remitimos las observaciones de la Empresa a la propuesta de contrato marco de mantenimiento 2027-2029. En particular, solicitamos revisar la cláusula décima sobre <mark>penalidades por incumplimiento</mark> y el plazo de preaviso para la terminación anticipada.</p>
          <p>Agradecemos su respuesta en un plazo de diez días hábiles para continuar con la formalización del contrato.</p>
          <p>Atentamente,</p>
          <div class="firma-visible"><svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="#0b1f4b" stroke-width="1.6" aria-hidden="true"><path d="M12 3l7 3v6c0 4-3 7-7 9-4-2-7-5-7-9V6z"/><path d="M9 12l2 2 4-4"/></svg><div><b>CARLOS JIMÉNEZ MORA</b>Jefatura · Área Legal<br>Firmado digitalmente · 20/11/2026 14:03:22 · PAdES-LTA</div></div>
          <div class="anotacion" id="anotacion" hidden><b>Nota de A. Vargas</b><br>Confirmar el plazo de preaviso con Finanzas. (Capa separada: no altera el documento.)</div>
          <div class="pie-doc"><div>Código seguro de verificación<br><b style="font-family:var(--mono);font-size:8px;color:#0b1f4b">EMP-CSV-7K2P-9QXM-41DA</b><br>Verifique en sgdi.empresa.com/verificar</div><canvas id="qr" width="21" height="21" aria-label="Código QR ilustrativo"></canvas></div>
        </article>
      </div>
    </div>
    <div class="tarjeta" style="padding:1rem">
      <div style="margin-bottom:14px">${pest('vis', [['firmas', 'Firmas'], ['meta', 'Metadatos'], ['prot', 'Protección'], ['premis', 'Eventos'], ['res', 'Resumen']])}</div>
      <div data-panel="vis-firmas" style="display:grid;gap:10px">
        <div class="firma-item"><div class="fila"><b class="pequeno">Carlos Jiménez Mora</b>${pastilla('Válida', 'ok', 'badge-check')}</div><span class="pequeno tenue">Persona física · CA SINPE · cadena completa</span><span class="pequeno">PAdES-LTA · sello TSA 20/11/2026 14:03:22</span></div>
        <div class="firma-item contra"><div class="fila"><b class="pequeno">Contrafirma · Gerencia General</b>${pastilla('Válida', 'ok', 'badge-check')}</div><span class="pequeno tenue">Certifica la firma anterior · leyenda «Visto bueno»</span><span class="pequeno">CAdES countersignature · 20/11/2026 15:38:09</span></div>
        <div class="aviso-banda info pequeno"><i data-lucide="info"></i><div>Estados: <b>válida</b>, <b>indeterminada</b> (p. ej. OCSP sin respuesta, se reintenta) e <b>inválida</b>. La representación visible nunca sustituye la validación criptográfica.</div></div>
        <button class="btn sec chico" type="button" data-toast="Informe de validación ETSI EN 319 102-1 (simulado)"><i data-lucide="file-check-2"></i>Informe de validación</button>
      </div>
      <div data-panel="vis-meta" hidden><dl class="dl">
        <dt>Identificador</dt><dd class="mono">9c2e41f0-…-7a31</dd><dt>Serie / tipo</dt><dd>LEG-02 › Carta <span class="origen hum">Persona</span></dd><dt>Asunto</dt><dd>Observaciones a la propuesta… <span class="origen ia">IA validada</span></dd><dt>Formato</dt><dd>PDF/A-2b · 184 KB</dd><dt>Estado</dt><dd>Definitivo</dd><dt>Confidencialidad</dt><dd>Interno</dd><dt>Idioma</dt><dd>Español</dd></dl></div>
      <div data-panel="vis-prot" hidden><dl class="dl">
        <dt>Proveedor</dt><dd>SharePoint Online · SGDI-Legal</dd><dt>Ruta</dt><dd class="mono" style="font-size:.72rem">/b7/2f/9c2e41f0.v3.enc</dd><dt>Cifrado</dt><dd>AES-256-GCM</dd><dt>DEK</dt><dd>Única para esta versión, envuelta</dd><dt>KEK</dt><dd class="mono">kek-interno-v3 · Key Vault HSM</dd><dt>SHA-256 claro</dt><dd class="mono" style="font-size:.72rem">7f3a9d…e02bc41e</dd><dt>SHA-256 cifrado</dt><dd class="mono" style="font-size:.72rem">c08e11…4d9a77f0</dd><dt>Réplica</dt><dd>S3 · Object Lock hasta 2036</dd><dt>Entrega</dt><dd>Transmisión por páginas; el archivo completo nunca sale del servidor</dd></dl></div>
      <div data-panel="vis-premis" hidden><ol class="linea-tiempo">
        <li class="firma"><b>Contrafirma</b><small>20/11 15:38 · Gerencia General · éxito</small></li>
        <li class="firma"><b>Firma digital + sello de tiempo</b><small>20/11 14:03 · C. Jiménez · TSA</small></li>
        <li><b>Cifrado y almacenamiento (v3)</b><small>20/11 14:03 · SharePoint + réplica S3 · verificado</small></li>
        <li><b>Conversión a PDF/A-2b</b><small>20/11 13:51 · válido</small></li>
        <li><b>Captura</b><small>20/11 13:51 · plantilla «Carta» · hash calculado</small></li>
      </ol></div>
      <div data-panel="vis-res" hidden><div class="aviso-banda ia pequeno"><i data-lucide="sparkles"></i><div><b>Generado por IA.</b> Puede contener imprecisiones. No forma parte del documento.</div></div><p class="pequeno suave" style="margin-top:10px">La Empresa pide a Cliente Norte revisar la cláusula de penalidades y el preaviso de terminación, con respuesta en 10 días hábiles.</p></div>
    </div>
  </div>`,
  init() {
    let zoom = 1, giro = 0; const pag = $('#pagina');
    const ap = () => { pag.style.transform = `scale(${zoom}) rotate(${giro}deg)`; $('#zoom-val').textContent = Math.round(zoom * 100) + ' %'; };
    $('#zoom-mas').addEventListener('click', () => { zoom = Math.min(1.6, zoom + .1); ap(); });
    $('#zoom-menos').addEventListener('click', () => { zoom = Math.max(.6, zoom - .1); ap(); });
    $('#rotar').addEventListener('click', () => { giro = (giro + 90) % 360; ap(); });
    $('#btn-anotar').addEventListener('click', e => { const b = e.currentTarget, v = b.getAttribute('aria-pressed') !== 'true'; b.setAttribute('aria-pressed', v); $('#anotacion').hidden = !v; });
    $('#btn-descargar').addEventListener('click', () => tostada('Descarga denegada (403): su privilegio no incluye «descargar». El intento quedó en la bitácora con la política que lo denegó.', 'error'));
    const c = $('#qr'), x = c.getContext('2d'); x.fillStyle = '#fff'; x.fillRect(0, 0, 21, 21); x.fillStyle = '#0b1f4b';
    let s = 7; const r = () => (s = (s * 9301 + 49297) % 233280) / 233280;
    for (let i = 0; i < 21; i++) for (let j = 0; j < 21; j++) if (r() > .52) x.fillRect(i, j, 1, 1);
    [[0, 0], [14, 0], [0, 14]].forEach(([a, b]) => { x.fillStyle = '#0b1f4b'; x.fillRect(a, b, 7, 7); x.fillStyle = '#fff'; x.fillRect(a + 1, b + 1, 5, 5); x.fillStyle = '#0b1f4b'; x.fillRect(a + 2, b + 2, 3, 3); });
  }
};

V.buscar = {
  migas: 'Trabajo|Búsqueda y asistente', hu: 'EP-13 · EP-19',
  html: () => `
  ${cab('Búsqueda y recuperación', 'Búsqueda', 'Solo verá resultados y extractos de documentos a los que tiene privilegio. El índice de búsqueda también está cifrado y aplica los mismos permisos.', ['HU-BUS-001…004', 'HU-IA-005', 'HU-IA-006'])}
  <form class="busqueda-grande" id="form-buscar" style="margin-bottom:12px">
    <i data-lucide="search" style="color:var(--icono)"></i>
    <label for="q" class="sr">Consulta</label>
    <input id="q" value="${(window.__consulta || 'contratos de mantenimiento con penalidades').replace(/"/g, '&quot;')}">
    <div class="seg" id="modo-busqueda" style="flex:none"><button type="button" aria-pressed="false" data-m="trad">Palabras</button><button type="button" aria-pressed="true" data-m="sem">Significado</button></div>
    <button class="btn" type="submit">Buscar</button>
  </form>
  <div class="espacio pequeno" style="margin-bottom:16px"><span class="tenue">23 resultados · 0,41 s · se omitieron resultados sin privilegio</span>
    <span class="fila-btn"><button class="btn fantasma chico" type="button" data-toast="Búsqueda guardada. Le avisaremos de documentos nuevos."><i data-lucide="bell-plus"></i>Guardar y recibir alertas</button><button class="btn fantasma chico" type="button" data-toast="Exportación CSV registrada en la bitácora"><i data-lucide="sheet"></i>Exportar CSV</button></span></div>
  <div class="rejilla" style="grid-template-columns:220px minmax(0,1fr) minmax(0,.85fr)" id="rejilla-buscar">
    <aside class="facetas tarjeta plana" aria-label="Filtros">
      ${[['Serie', [['Contratos con clientes', 14, 1], ['Correspondencia', 6], ['Compras', 3]]], ['Tipo documental', [['Contrato', 8], ['Carta', 10], ['Informe', 5]]], ['Año', [['2026', 11, 1], ['2025', 7, 1], ['2024 o antes', 5]]], ['Confidencialidad', [['Interno', 19], ['Confidencial', 4]]]].map(([h, ops]) => `<div class="faceta"><h3>${h}</h3>${ops.map(([n, c, m]) => `<label><input type="checkbox" ${m ? 'checked' : ''}>${n}<span>${c}</span></label>`).join('')}</div>`).join('')}
    </aside>
    <div class="tarjeta">
      ${[['#expediente', 'EXP-LEG-2026-0042 · Contrato marco de servicios · Cliente Norte S.A.', [pastilla('En trámite', 'info'), pastilla('Expediente · 14 folios')], 'Legal · 2026', '…contrato marco de <mark>mantenimiento</mark> 2027-2029… revisar la cláusula décima sobre <mark>penalidades</mark> por incumplimiento…', 'Trata de mantenimiento y menciona penalidades (similitud 0,89).'],
         ['#expediente', 'EXP-LEG-2025-0117 · Servicios de soporte · Cliente Sur S.A.', [pastilla('Cerrado'), pastilla('Expediente · 22 folios')], 'Legal · 2025', '…multas por atraso en la atención de <mark>incidencias</mark> y descuentos por nivel de servicio…', '«Multas» y «descuentos por nivel de servicio» equivalen a penalidades (similitud 0,84).'],
         ['#visor', 'FIN-INF-0233-2026 · Análisis de riesgo del cliente', [pastilla('Informe')], 'Folio 004 de EXP-LEG-2026-0042', '…el impacto financiero de las <mark>penalidades</mark> propuestas no supera el 3 % del valor anual…', 'Analiza el efecto de las penalidades del contrato (similitud 0,77).']
        ].map(([h, t, ps, u, ex, por]) => `<div class="resultado"><a class="tit" href="${h}">${t}</a><div class="fila-btn" style="gap:6px">${ps.join('')}<span class="pequeno tenue">${u}</span></div><p>${ex}</p><div class="porque"><i data-lucide="sparkles"></i><span>Aparece porque: ${por}</span></div></div>`).join('')}
      <div class="resultado"><span class="tit tenue" style="font-weight:700">Resultado oculto</span><p class="tenue">Hay 2 documentos más que coinciden, pero son de otra área. No se muestra ni su título.</p><div><button class="btn sec chico" type="button" id="btn-pedir-acceso"><i data-lucide="key-round"></i>Solicitar acceso</button></div></div>
    </div>
    <div class="tarjeta" style="display:grid;gap:12px;align-content:start">
      <div class="tarjeta-cab" style="margin:0"><div><h2>Asistente documental</h2><p>Responde solo con documentos a los que usted tiene acceso</p></div>${pastilla('IA', 'ia', 'bot')}</div>
      <div class="chat" id="chat">
        <div class="burbuja yo">¿Qué observó Legal en el contrato con Cliente Norte?</div>
        <div class="burbuja ia">Legal pidió revisar la <b>cláusula de penalidades</b> y el <b>plazo de preaviso</b> para terminación anticipada<sup><a href="#visor">1</a></sup>. El cliente aceptó el preaviso pero mantuvo las penalidades<sup><a href="#visor">2</a></sup>.<div class="fuentes"><span>1 · LEG-CAR-0412-2026, folio 012</span><span>2 · CNORTE-LEG-1103-2026, folio 013</span></div></div>
      </div>
      <form id="form-chat" style="display:flex;gap:8px"><label for="chat-in" class="sr">Pregunta al asistente</label><input class="entrada" id="chat-in" placeholder="Pregunte sobre sus expedientes…"><button class="btn" type="submit" aria-label="Enviar"><i data-lucide="send"></i></button></form>
      <p class="pequeno tenue">Las conversaciones quedan en la bitácora. Si no hay evidencia, el asistente lo dice.</p>
    </div>
  </div>`,
  init() {
    window.__consulta = '';
    $$('#modo-busqueda button').forEach(b => b.addEventListener('click', () => { $$('#modo-busqueda button').forEach(x => x.setAttribute('aria-pressed', x === b)); $$('.porque').forEach(p => p.hidden = b.dataset.m !== 'sem'); }));
    $('#form-buscar').addEventListener('submit', e => { e.preventDefault(); tostada('Búsqueda ejecutada · resultados filtrados por sus privilegios'); });
    $('#btn-pedir-acceso').addEventListener('click', () => dialogo({ titulo: 'Solicitar acceso', sub: 'La jefatura dueña de la información decide; el acceso expira solo',
      cuerpo: `<label class="campo"><span>Alcance</span><select><option>Ver metadatos y visualizar</option><option>Visualizar y descargar</option></select></label><label class="campo"><span>Hasta</span><input type="date" value="2026-12-12"></label><label class="campo"><span>Justificación <em>*</em></span><textarea>Comparar cláusulas de penalidades con contratos de Compras.</textarea></label>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Solicitud enviada a la jefatura de Compras" data-toast-tipo="ok">Enviar solicitud</button>' }));
    $('#form-chat').addEventListener('submit', async e => {
      e.preventDefault(); const q = $('#chat-in').value.trim(); if (!q) return; const chat = $('#chat');
      chat.insertAdjacentHTML('beforeend', '<div class="burbuja yo"></div>'); chat.lastElementChild.textContent = q; $('#chat-in').value = '';
      await esperar(600);
      const conocido = /plazo|vence|preaviso|d[ií]as/i.test(q);
      chat.insertAdjacentHTML('beforeend', conocido
        ? `<div class="burbuja ia">El cliente tiene <b>10 días hábiles</b> desde el 20/11/2026 para responder<sup><a href="#visor">1</a></sup>.<div class="fuentes"><span>1 · LEG-CAR-0412-2026, folio 012</span></div></div>`
        : `<div class="burbuja ia">No encuentro información sobre eso en los documentos a los que usted tiene acceso.</div>`);
      chat.scrollTop = chat.scrollHeight;
    });
  }
};
