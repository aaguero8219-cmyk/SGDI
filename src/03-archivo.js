/* ═════ Archivo: clasificación, retención, transferencias, preservación, verificador ═════ */

const SERIES = {
  leg02: { cod: 'LEG-02', n: 'Contratos con clientes', u: 'Legal', ges: '5 años desde vencimiento', cen: '5 años', disp: 'Eliminación con acta', vcc: false, acc: 'Interno', exp: true, contra: 'Gerencia General en contratos > US$100 000', fund: 'Prescripción civil y comercial', alm: 'SharePoint Online + réplica S3', tipos: ['Propuesta', 'Contrato', 'Adenda', 'Acta de aceptación', 'Carta'] },
  leg05: { cod: 'LEG-05', n: 'Procesos judiciales', u: 'Legal', ges: 'Hasta sentencia firme + 2 años', cen: '10 años', disp: 'Selección', vcc: false, acc: 'Confidencial', exp: true, contra: 'No se exige', fund: 'Defensa legal de la Empresa', alm: 'NAS on-premise + réplica S3', tipos: ['Demanda', 'Contestación', 'Resolución', 'Sentencia'] },
  fin01: { cod: 'FIN-01', n: 'Comprobantes contables', u: 'Finanzas', ges: '2 años', cen: 'Mientras la Administración Tributaria pueda fiscalizar', disp: 'Eliminación con acta', vcc: false, acc: 'Interno', exp: false, contra: 'No se exige', fund: 'Código de Normas y Procedimientos Tributarios', alm: 'S3 · Glacier tras 2 años', tipos: ['Factura electrónica', 'Nota de crédito', 'Asiento contable'] },
  gg04: { cod: 'GG-04', n: 'Actas de Junta Directiva', u: 'Gerencia General', ges: '5 años', cen: 'Permanente', disp: 'Conservación permanente', vcc: true, acc: 'Confidencial', exp: false, contra: 'Secretaría de Junta Directiva', fund: 'Código de Comercio (libros legales)', alm: 'NAS on-premise + S3 Object Lock', tipos: ['Acta ordinaria', 'Acta extraordinaria', 'Acuerdo'] },
  th02: { cod: 'TH-02', n: 'Expedientes de personal', u: 'Talento Humano', ges: 'Mientras dure la relación laboral', cen: '10 años desde el cese', disp: 'Eliminación con acta', vcc: false, acc: 'Confidencial', exp: true, contra: 'No se exige', fund: 'Código de Trabajo · Ley 8968', alm: 'NAS on-premise + réplica S3', tipos: ['Contrato laboral', 'Acción de personal', 'Evaluación', 'Incapacidad'] }
};

V.clasificacion = {
  migas: 'Archivo|Cuadro de clasificación', hu: 'EP-02 · EP-18',
  html: `
  ${cab('Organización archivística · P-03', 'Cuadro de clasificación', 'Versión 4, oficializada el 15/03/2026 por el Comité de Gestión Documental. Los cambios de versión no alteran las clasificaciones históricas.', ['HU-CLA-001…006', 'HU-RET-001', 'HU-CON-003'], `<button class="btn sec" type="button" data-toast="Cuadro exportado (PDF/A firmado y CSV)"><i data-lucide="download"></i>Exportar</button><button class="btn" type="button" data-toast="Borrador de la versión 5 creado; requiere aprobación del comité"><i data-lucide="git-branch-plus"></i>Nueva versión</button>`)}
  <div class="rejilla r-lateral">
    <div class="tarjeta" style="padding:1rem">
      <ul class="arbol" id="arbol">
        <li><button type="button"><i data-lucide="landmark"></i>Fondo Empresa <span class="cod">EMP</span></button>
          <ul>
            <li><button type="button"><i data-lucide="folder"></i>Gerencia General <span class="cod">GG</span></button><ul><li><button type="button" data-serie="gg04"><i data-lucide="files"></i>Actas de Junta Directiva <span class="cod">GG-04</span></button></li></ul></li>
            <li><button type="button"><i data-lucide="folder"></i>Legal <span class="cod">LEG</span></button><ul>
              <li><button type="button" data-serie="leg02" aria-current="true"><i data-lucide="files"></i>Contratos con clientes <span class="cod">LEG-02</span></button></li>
              <li><button type="button" data-serie="leg05"><i data-lucide="files"></i>Procesos judiciales <span class="cod">LEG-05</span></button></li></ul></li>
            <li><button type="button"><i data-lucide="folder"></i>Finanzas <span class="cod">FIN</span></button><ul><li><button type="button" data-serie="fin01"><i data-lucide="files"></i>Comprobantes contables <span class="cod">FIN-01</span></button></li></ul></li>
            <li><button type="button"><i data-lucide="folder"></i>Talento Humano <span class="cod">TH</span></button><ul><li><button type="button" data-serie="th02"><i data-lucide="files"></i>Expedientes de personal <span class="cod">TH-02</span></button></li></ul></li>
          </ul>
        </li>
      </ul>
    </div>
    <div class="tarjeta" id="serie-detalle"></div>
  </div>`,
  init() {
    const pintar = k => {
      const s = SERIES[k];
      $('#serie-detalle').innerHTML = `
        <div class="tarjeta-cab"><div><span class="mono tenue">EMP-${s.cod}</span><h2 style="font-size:1.25rem;margin-top:4px">${s.n}</h2><p>${s.u}</p></div>
          <div class="fila-btn">${s.vcc ? pastilla('Conservación permanente', 'oro', 'landmark') : ''}${pastilla('TRD v3 aprobada', 'ok')}</div></div>
        <div class="rejilla r-2" style="gap:20px">
          <dl class="dl"><dt>Plazo en gestión</dt><dd>${s.ges}</dd><dt>Plazo en central</dt><dd>${s.cen}</dd><dt>Disposición final</dt><dd>${s.disp}</dd><dt>Fundamento</dt><dd>${s.fund}</dd></dl>
          <dl class="dl"><dt>Confidencialidad</dt><dd>${s.acc} (se hereda)</dd><dt>Requiere expediente</dt><dd>${s.exp ? 'Sí, con índice firmado' : 'No: se organiza en la serie'}</dd><dt>Contrafirma</dt><dd>${s.contra}</dd><dt>Almacenamiento</dt><dd>${s.alm}</dd></dl>
        </div>
        <h3 style="margin:18px 0 8px">Tipos documentales</h3>
        <div class="fila-btn">${s.tipos.map(t => pastilla(t)).join('')}</div>
        ${s.vcc ? '<div class="aviso-banda aviso pequeno" style="margin-top:16px"><i data-lucide="shield"></i><div>Serie protegida: el sistema impide su eliminación.</div></div>' : ''}
        <div class="fila-btn" style="margin-top:18px"><button class="btn sec chico" type="button" data-toast="Reclasificación: requiere rol autorizado y motivo; notifica al área"><i data-lucide="replace"></i>Reclasificar documentos</button><button class="btn sec chico" type="button" data-toast="Historial de versiones de la serie (simulado)"><i data-lucide="history"></i>Historial</button></div>`;
      iconos();
    };
    $$('#arbol button[data-serie]').forEach(b => b.addEventListener('click', () => { $$('#arbol button').forEach(x => x.removeAttribute('aria-current')); b.setAttribute('aria-current', 'true'); pintar(b.dataset.serie); }));
    pintar('leg02');
  }
};

V.retencion = {
  migas: 'Archivo|Retención y disposición', hu: 'P-09 · EP-08',
  html: `
  ${cab('Valoración y disposición final · P-09', 'Retención y disposición', 'Solo se puede eliminar lo que tiene tabla de retención aprobada y plazo cumplido. Toda eliminación exige doble aprobación, deja un acta firmada y destruye las claves de cifrado (borrado criptográfico).', ['HU-RET-001…008', 'HU-ACC-011', 'HU-SAL-008'])}
  <div class="aviso-banda aviso" style="margin-bottom:16px"><i data-lucide="gavel"></i><div><b>Bloqueo técnico.</b> Sin tabla de retención aprobada, antes de cumplirse el plazo o con un legal hold vigente, el sistema no permite eliminar. En entidades públicas aplica además la Ley 7202 (arts. 35-36).</div></div>
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="circle-check"></i>Elegibles</span><span class="val">1</span><small>2.318 documentos · 4,1 GB</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="calendar-clock"></i>Próximas a disposición</span><span class="val">6</span><small>En los próximos 6 meses</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="lock"></i>Con legal hold</span><span class="val">2</span><small>Procesos judiciales activos</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="landmark"></i>Permanentes</span><span class="val">4</span><small>Nunca se eliminan</small></div>
  </div>
  <div class="tarjeta" style="margin-bottom:16px">
    <div class="tarjeta-cab"><div><h2>Agrupaciones con plazo por vencer o vencido</h2><p>Seleccione y proponga la eliminación</p></div><button class="btn peligro" type="button" id="btn-proponer"><i data-lucide="trash-2"></i>Proponer eliminación</button></div>
    <div id="ret-mensaje"></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th><span class="sr">Seleccionar</span></th><th>Agrupación</th><th>Área</th><th>Fechas</th><th>Tabla</th><th>Plazo</th><th>Situación</th></tr></thead><tbody>
      ${[['ok', 'Correspondencia general', 'GG-01 · 2.318 documentos · 4,1 GB', 'Gerencia General', '2014 – 2015', pastilla('v3 aprobada', 'ok'), 'Cumplido 31/12/2025', pastilla('Elegible', 'ok')],
         ['hold', 'Contratos · Distribuidora Este', 'LEG-02 · 31 expedientes', 'Legal', '2009 – 2011', pastilla('v3 aprobada', 'ok'), 'Cumplido 31/12/2024', pastilla('Legal hold', 'error', 'lock')],
         ['vcc', 'Actas de Junta Directiva', 'GG-04 · 412 actas', 'Gerencia General', '1998 – 2006', pastilla('v3 aprobada', 'ok'), 'No aplica', pastilla('Permanente', 'oro', 'landmark')],
         ['plazo', 'Comprobantes contables', 'FIN-01 · 18.440 documentos', 'Finanzas', '2022', pastilla('v2 aprobada', 'ok'), 'Cumple 31/12/2026', pastilla('Plazo no cumplido', 'aviso')],
         ['sintabla', 'Material de capacitación', 'Sin serie · 640 documentos', 'Talento Humano', '2015 – 2017', pastilla('Sin tabla', 'error'), '—', pastilla('Requiere valoración', 'error')]
        ].map(([k, n, s, a, f, t, p, e]) => `<tr><td><input type="checkbox" data-ret="${k}" aria-label="Seleccionar ${n}"></td><td><div class="doc"><b>${n}</b><small>${s}</small></div></td><td>${a}</td><td class="num">${f}</td><td>${t}</td><td class="num">${p}</td><td>${e}</td></tr>`).join('')}
    </tbody></table></div>
  </div>
  <div class="tarjeta" id="propuesta" hidden></div>`,
  init() {
    $('#btn-proponer').addEventListener('click', () => {
      const sel = $$('[data-ret]:checked').map(c => c.dataset.ret), msg = $('#ret-mensaje');
      if (!sel.length) { msg.innerHTML = `<div class="aviso-banda info pequeno" style="margin-bottom:12px"><i data-lucide="info"></i><div>Seleccione al menos una agrupación.</div></div>`; iconos(); return; }
      const av = [];
      if (sel.includes('plazo') || sel.includes('sintabla')) av.push(`<div class="aviso-banda error pequeno" style="margin-bottom:8px"><i data-lucide="ban"></i><div><b>Operación bloqueada.</b> ${sel.includes('sintabla') ? '«Material de capacitación» no tiene tabla de retención aprobada. ' : ''}${sel.includes('plazo') ? '«Comprobantes contables 2022» aún no cumple su plazo. ' : ''}Se notificó al oficial de seguridad.</div></div>`);
      if (sel.includes('hold')) av.push(`<div class="aviso-banda aviso pequeno" style="margin-bottom:8px"><i data-lucide="lock"></i><div><b>Excluida por legal hold:</b> proceso judicial 21-000123-0180-CI, vigente hasta sentencia firme.</div></div>`);
      if (sel.includes('vcc')) av.push(`<div class="aviso-banda aviso pequeno" style="margin-bottom:8px"><i data-lucide="landmark"></i><div><b>Excluida:</b> las actas de Junta Directiva son de conservación permanente.</div></div>`);
      msg.innerHTML = av.join('');
      if (sel.includes('ok')) {
        const p = $('#propuesta'); p.hidden = false;
        p.innerHTML = `<div class="tarjeta-cab"><div><div class="fila-btn" style="gap:6px"><span class="mono tenue">ELM-2026-007</span><span class="pastilla aviso" id="elm-estado">Esperando segunda aprobación</span></div><h2 style="margin-top:6px">Eliminación de Correspondencia general 2014-2015</h2><p>2.318 documentos · 4,1 GB · borrado criptográfico (NIST SP 800-88) en SharePoint, S3 y NAS</p></div><button class="btn sec chico" type="button" id="ver-acta"><i data-lucide="file-text"></i>Ver acta (borrador)</button></div>
          <div class="rejilla r-2" style="gap:12px">
            <div class="tarjeta plana" style="padding:.9rem"><span class="pequeno tenue">Proponente</span><b style="display:block">María Fernanda Solís · Gestora documental</b>${pastilla('Propuso 28/11/2026', 'ok', 'check')}</div>
            <div class="tarjeta plana" style="padding:.9rem" id="aprobador"><span class="pequeno tenue">Aprobador (Gerencia o delegado)</span><b style="display:block">Gerencia General</b><div class="fila-btn" style="margin-top:8px"><button class="btn sec chico" type="button" id="aprobar-yo">Aprobar yo misma</button><button class="btn chico" type="button" id="aprobar-jer">Simular aprobación de Gerencia</button></div></div>
          </div>`;
        iconos();
        $('#ver-acta').addEventListener('click', () => dialogo({ titulo: 'Acta de eliminación (borrador)', sub: 'Se firma y se conserva permanentemente al ejecutarse',
          cuerpo: `<div class="acta"><h4>ACTA DE ELIMINACIÓN ELM-2026-007</h4><dl class="dl"><dt>Área productora</dt><dd>Gerencia General</dd><dt>Serie / tipos</dt><dd>GG-01 Correspondencia general · cartas enviadas y recibidas</dd><dt>Fechas extremas</dt><dd>2014 – 2015</dd><dt>Cantidad y tamaño</dt><dd>2.318 documentos · 4,1 GB</dd><dt>Respaldo</dt><dd>Tabla de retención v3, aprobada por el Comité de Gestión Documental (sesión 03-2025)</dd><dt>Método</dt><dd>Destrucción de 2.318 DEK + borrado de objetos y réplicas · NIST SP 800-88 «purgar»</dd><dt>Ubicaciones</dt><dd>SharePoint SGDI-GG · S3 sgdi-replica · NAS-SJO-01</dd><dt>Proponente</dt><dd>María Fernanda Solís</dd><dt>Aprobador</dt><dd>Gerencia General</dd></dl><p class="pequeno tenue">Se conservan permanentemente los metadatos esenciales de lo eliminado.</p></div>` }));
        $('#aprobar-yo').addEventListener('click', () => tostada('Bloqueado por segregación de funciones: quien propone no puede aprobar. Intento registrado.', 'error'));
        $('#aprobar-jer').addEventListener('click', () => {
          $('#aprobador').innerHTML = `<span class="pequeno tenue">Aprobador (Gerencia o delegado)</span><b style="display:block">Gerencia General</b>${pastilla('Aprobó 28/11/2026', 'ok', 'check')}`;
          $('#elm-estado').outerHTML = '<span class="pastilla info">Ventana de gracia · 30 días</span>';
          p.insertAdjacentHTML('beforeend', `<div class="aviso-banda info pequeno" style="margin-top:12px"><i data-lucide="hourglass"></i><div style="display:grid;gap:8px"><div>La eliminación se ejecutará el <b>28/12/2026</b>. Hasta entonces la operación es reversible. Al ejecutarse se destruyen las claves, se firma el acta y se conserva permanentemente.</div><div><button class="btn sec chico" type="button" id="revertir"><i data-lucide="undo-2"></i>Revertir eliminación</button></div></div></div>`);
          iconos(); $('#revertir').addEventListener('click', () => { p.hidden = true; tostada('Eliminación revertida durante la ventana de gracia. Registrado en la bitácora.', 'ok'); });
        });
      }
      iconos();
    });
  }
};

V.transferencias = {
  migas: 'Archivo|Transferencias|TR-2026-014', hu: 'P-06 · EP-09 · EP-10',
  html: `
  ${cab('Traslados documentales · P-06', 'Transferencias', 'El sistema coteja la lista de remisión firmada contra lo transferido y verifica los hashes antes y después. Al aceptar, cambia la custodia y, si la política lo indica, el nivel de almacenamiento.', ['HU-TRA-001…006', 'HU-PRE-002', 'HU-PRE-003'])}
  <div class="rejilla r-principal">
    <div class="tarjeta">
      <div class="tarjeta-cab">
        <div><div class="fila-btn" style="gap:6px"><span class="mono tenue">TR-2026-014</span>${pastilla('Por revisar', 'aviso')}</div><h2 style="margin-top:6px">Legal → Archivo central</h2><p>Lista de remisión firmada por Carlos Jiménez Mora el 22/11/2026</p></div>
        <div class="fila-btn"><button class="btn sec" type="button" data-toast="Transferencia devuelta con motivo: falta EXP-LEG-2014-0031" data-toast-tipo="aviso"><i data-lucide="undo-2"></i>Devolver con motivo</button><button class="btn" type="button" data-toast="No se puede aceptar con diferencias en el cotejo. Devuelva o pida el expediente faltante." data-toast-tipo="error"><i data-lucide="check"></i>Aceptar transferencia</button></div>
      </div>
      <h3 style="margin-bottom:8px">Cotejo automático</h3>
      <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Elemento</th><th>Declarado</th><th>Recibido</th><th>Resultado</th></tr></thead><tbody>
        <tr><td>Series</td><td>LEG-02, LEG-05</td><td>LEG-02, LEG-05</td><td>${pastilla('Coincide', 'ok')}</td></tr>
        <tr><td>Fechas extremas</td><td class="num">2012 – 2016</td><td class="num">2012 – 2016</td><td>${pastilla('Coincide', 'ok')}</td></tr>
        <tr><td>Expedientes</td><td class="num">48</td><td class="num">47</td><td>${pastilla('Falta 1', 'error')}</td></tr>
        <tr><td>Tamaño</td><td class="num">3,21 GB</td><td class="num">3,18 GB</td><td>${pastilla('−30 MB', 'aviso')}</td></tr>
        <tr><td>Hashes</td><td class="num">1.912 objetos</td><td class="num">1.889 / 1.889</td><td>${pastilla('Íntegros', 'ok')}</td></tr>
      </tbody></table></div>
      <div class="aviso-banda error pequeno" style="margin-top:12px"><i data-lucide="circle-alert"></i><div>No se recibió <b>EXP-LEG-2014-0031</b>, consignado en la línea 27 de la lista de remisión.</div></div>
    </div>
    <div class="pila">
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Al aceptar</h2></div><div class="lista">
        <div><span class="ico-c"><i data-lucide="arrow-right-left"></i></span><div class="txt"><b>La custodia pasa al archivo central</b><small>Legal conserva solo la consulta</small></div></div>
        <div><span class="ico-c"><i data-lucide="key-round"></i></span><div class="txt"><b>Se recalculan los privilegios</b><small>Automático y auditado</small></div></div>
        <div><span class="ico-c"><i data-lucide="database"></i></span><div class="txt"><b>Se mueve a almacenamiento frío</b><small>Regla ALM-05: S3 Glacier · re-envoltura de claves sin descifrar</small></div></div>
      </div></div>
      <div class="tarjeta"><div class="tarjeta-cab"><div><h2>Paquete de preservación</h2><p>SIP-2026-002 · Actas de Junta Directiva 1998-2006</p></div>${pastilla('METS + PREMIS', 'oro')}</div>
        <div class="proceso">${['metsHdr · encabezado', 'dmdSec · descripción ISAD-G', 'amdSec · PREMIS y validación de firmas', 'fileSec · 412 archivos con hash', 'structMap · según índice'].map(x => `<div><i data-lucide="circle-check" style="color:var(--ok)"></i>${x}</div>`).join('')}</div>
        <button class="btn sec chico" type="button" style="margin-top:12px" data-toast="Paquete validado contra el perfil METS de la Empresa v1.2"><i data-lucide="package-check"></i>Validar paquete</button>
      </div>
    </div>
  </div>`
};

V.preservacion = {
  migas: 'Archivo|Preservación', hu: 'P-07 · EP-06 · EP-10',
  html: `
  ${cab('Custodia y almacenamiento · P-07', 'Preservación digital', 'Repositorio alineado a OAIS, cifrado, inmutable y verificado. Las firmas se resellan antes de expirar.', ['HU-RES-001…006', 'HU-PRE-001…008', 'HU-SAL-002', 'HU-SAL-003'], `<button class="btn" type="button" data-toast="Campaña de resello programada por serie y prioridad"><i data-lucide="stamp"></i>Nueva campaña de resello</button>`)}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="shield-check"></i>Integridad verificada</span><span class="val">100 %</span><small>1.284.611 objetos · ciclo de 30 días</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="stamp"></i>Por resellar (90 días)</span><span class="val">1.240</span><small>Próxima tarea: 1/12 a las 02:00</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="lock-keyhole"></i>Inmutabilidad</span><span class="val">WORM</span><small>S3 Object Lock + snapshots del NAS</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="life-buoy"></i>Último simulacro</span><span class="val">2 h 40</span><small>RTO real (meta 4 h) · 14/09/2026</small></div>
  </div>
  <div class="rejilla r-2">
    <div class="tarjeta">
      <div class="tarjeta-cab"><h2>Vigencia de las firmas custodiadas</h2><span class="pequeno tenue">Alertas a 6 y 3 meses</span></div>
      <div style="display:grid;gap:14px">
        <div><div class="espacio pequeno"><span>LTA con sello vigente más de 1 año</span><b class="num">1.198.402</b></div><div class="barra ok"><span style="width:93%"></span></div></div>
        <div><div class="espacio pequeno"><span>Sello vence en 3 a 12 meses</span><b class="num">84.969</b></div><div class="barra"><span style="width:6.6%"></span></div></div>
        <div><div class="espacio pequeno"><span>Sello vence en menos de 90 días</span><b class="num">1.240</b></div><div class="barra aviso"><span style="width:2%"></span></div></div>
      </div>
      <h3 style="margin:18px 0 8px">Última tarea de resello</h3>
      <div class="lista">
        <div><span class="ico-c ok"><i data-lucide="circle-check"></i></span><div class="txt"><b>2.904 documentos resellados</b><small>01/11/2026 · SHA-512 · PAdES-LTA / XAdES-A</small></div></div>
        <div><span class="ico-c error"><i data-lucide="circle-x"></i></span><div class="txt"><b>3 fallaron y se reintentan</b><small>OCSP sin respuesta · escala si persiste 15 días antes del vencimiento</small></div></div>
      </div>
    </div>
    <div class="pila">
      <div class="tarjeta">
        <div class="tarjeta-cab"><h2>Copias de respaldo 3-2-1-1-0</h2>${pastilla('Cumple', 'ok')}</div>
        <div class="copias"><div><b>3</b><small>copias</small></div><div><b>2</b><small>tecnologías: nube y NAS</small></div><div><b>1</b><small>fuera de sitio (S3)</small></div><div><b>1</b><small>inmutable (Object Lock)</small></div><div><b>0</b><small>errores al restaurar</small></div></div>
      </div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Formatos en riesgo</h2></div><div class="lista">
        <div><span class="ico-c aviso"><i data-lucide="file-warning"></i></span><div class="txt"><b>412 archivos .doc (Word 97-2003)</b><small>Migración a PDF/A planificada · se conserva el original</small></div></div>
        <div><span class="ico-c"><i data-lucide="file-check-2"></i></span><div class="txt"><b>98,7 % en formatos de preservación</b><small>PDF/A, TIFF, XML, CSV</small></div></div>
      </div></div>
    </div>
  </div>`
};

V.verificar = {
  migas: 'Servicios|Verificar autenticidad', hu: 'EP-07 · HU-VIS-006',
  html: `
  <div style="max-width:760px;margin:0 auto">
    ${cab('Verificador público · sin inicio de sesión', 'Verificar un documento de la Empresa', 'Escriba el código seguro de verificación (CSV) impreso al pie del documento o escanee su código QR.', ['HU-VIS-006', 'HU-CAP-002'])}
    <form class="busqueda-grande" id="form-csv" style="margin-bottom:16px">
      <i data-lucide="qr-code" style="color:var(--icono)"></i><label for="csv" class="sr">Código seguro de verificación</label>
      <input id="csv" class="mono" value="EMP-CSV-7K2P-9QXM-41DA" autocomplete="off" spellcheck="false"><button class="btn" type="submit">Verificar</button>
    </form>
    <div id="csv-resultado"></div>
  </div>`,
  init() {
    const verificar = () => {
      const v = $('#csv').value.trim().toUpperCase(), r = $('#csv-resultado');
      r.innerHTML = /^EMP-CSV-(7K2P-9QXM-41DA|3RTW-88KD-0PQE)$/.test(v)
        ? `<div class="tarjeta"><div class="tarjeta-cab"><div>${pastilla('Documento auténtico', 'ok', 'badge-check')}<h2 style="margin-top:10px;font-size:1.2rem">Carta LEG-CAR-0412-2026</h2><p>Emitida por la Empresa · Área Legal</p></div></div>
           <dl class="dl"><dt>Fecha</dt><dd>20/11/2026</dd><dt>Firmas</dt><dd>1 válida (PAdES-LTA) + contrafirma válida</dd><dt>Sello de tiempo</dt><dd>20/11/2026 14:03:22</dd><dt>SHA-256</dt><dd class="mono" style="font-size:.74rem">7f3a9d0c41b2…e02bc41e</dd></dl>
           <div class="aviso-banda info pequeno" style="margin-top:14px"><i data-lucide="lock"></i><div>El contenido no se muestra porque el documento es de uso <b>interno</b>. Compare el hash con el de su copia.</div></div></div>`
        : `<div class="aviso-banda error"><i data-lucide="circle-x"></i><div><b>No encontramos ese código.</b> Revise que tenga el formato EMP-CSV-XXXX-XXXX-XXXX.</div></div>`;
      iconos();
    };
    $('#form-csv').addEventListener('submit', e => { e.preventDefault(); verificar(); }); verificar();
  }
};
