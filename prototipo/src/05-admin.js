/* ═════ Administración: almacenamiento y cifrado, parametrización, integraciones, reportes ═════ */

const PROVEEDORES = [
  { k: 'sp', n: 'SharePoint Online', sub: 'empresa.sharepoint.com/sites/SGDI', color: '#038387', ico: 'cloud', estado: 'Conectado', uso: 2.4, cap: 25, obj: '512.300', lat: '180 ms',
    datos: [['Bibliotecas', 'SGDI-Legal, SGDI-Finanzas, SGDI-Compras, SGDI-GG'], ['Autenticación', 'Registro de aplicación con permiso Sites.Selected (solo el sitio SGDI) y certificado en Key Vault'], ['Cifrado', 'AES-256-GCM en el SGDI antes de subir + cifrado en reposo de Microsoft 365'], ['Qué ve SharePoint', 'Archivos .enc con nombre opaco; sin títulos ni metadatos legibles'], ['Uso recomendado', 'Documentos Interno y Público en trámite']] },
  { k: 's3', n: 'Amazon S3', sub: 'sgdi-principal · sgdi-replica (us-east-1)', color: '#c7511f', ico: 'database', estado: 'Conectado', uso: 31.2, cap: 100, obj: '1.284.611', lat: '95 ms',
    datos: [['Autenticación', 'Rol IAM con federación OIDC; sin claves de acceso fijas'], ['Cifrado', 'Cifrado de cliente AES-256-GCM + SSE-KMS con clave de la Empresa'], ['Inmutabilidad', 'Object Lock en modo cumplimiento + versionado'], ['Red', 'Punto de conexión privado; acceso público bloqueado'], ['Compatibles', 'También MinIO, Wasabi u otro servicio compatible con S3']] },
  { k: 'nas', n: 'NAS corporativo', sub: '\\\\nas-sjo-01\\sgdi$ (on-premise)', color: '#1e4fd8', ico: 'server', estado: 'Conectado', uso: 9.8, cap: 20, obj: '214.880', lat: '12 ms',
    datos: [['Protocolo', 'SMB 3.1.1 con cifrado AES-256-GCM en tránsito · también NFS 4.1 con krb5p'], ['Autenticación', 'Kerberos con cuenta de servicio administrada (gMSA)'], ['Cifrado', 'AES-256-GCM en el SGDI antes de escribir; el NAS solo guarda texto cifrado'], ['Inmutabilidad', 'Instantáneas WORM cada hora, retenidas 35 días'], ['Uso recomendado', 'Confidencial y datos personales sensibles']] }
];
const REGLAS_ALM = [
  ['ALM-01', 'Confidencial', 'NAS corporativo', 'S3 · Object Lock', 'kek-confidencial-v2'],
  ['ALM-02', 'Datos personales sensibles (cualquier nivel)', 'NAS corporativo', 'S3 · región aprobada', 'kek-sensible-v1'],
  ['ALM-03', 'Interno o Público, en trámite', 'SharePoint Online', 'S3 · Object Lock', 'kek-interno-v3'],
  ['ALM-04', 'Bitácora y actas de eliminación', 'S3 · Object Lock', 'NAS · WORM', 'kek-bitacora-v2'],
  ['ALM-05', 'Transferido al archivo central', 'S3 · Glacier Deep Archive', 'NAS', 'kek-archivo-v1'],
  ['ALM-06', 'Comprobantes FIN-01 con más de 2 años', 'S3 · Glacier', '—', 'kek-interno-v3'],
  ['ALM-99', 'Cualquier otro caso', 'SharePoint Online', 'S3', 'kek-interno-v3']
];

V.almacenamiento = {
  migas: 'Seguridad|Almacenamiento y cifrado', hu: 'EP-20 · P-07',
  html: `
  ${cab('Seguridad del almacenamiento · ISO/IEC 27040 · NIST SP 800-57', 'Almacenamiento y cifrado', 'Los documentos se cifran en el SGDI antes de llegar a SharePoint Online, Amazon S3 o el NAS. Cada versión tiene su propia clave; ningún proveedor puede leer el contenido.', ['HU-SAL-001…010', 'HU-PRE-008', 'RNF-SEG-004'], `<button class="btn" type="button" id="btn-agregar-prov"><i data-lucide="plus"></i>Agregar proveedor</button>`)}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="lock-keyhole"></i>Objetos cifrados</span><span class="val">100 %</span><small>2.011.791 objetos · 0 en claro</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="hard-drive"></i>Proveedores</span><span class="val">3</span><small>Todos conectados</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="key-round"></i>Claves maestras</span><span class="val">6</span><small>En HSM · ninguna exportable</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="refresh-cw"></i>Última rotación</span><span class="val">Hoy</span><small>kek-interno-v3 · 02:00</small></div>
  </div>
  <div style="margin-bottom:16px">${pest('alm', [['prov', 'Proveedores'], ['reglas', 'Reglas de ubicación'], ['claves', 'Cifrado y claves'], ['mig', 'Migraciones', 1], ['salud', 'Salud y recuperación']])}</div>
  <div data-panel="alm-prov">
    <div class="rejilla r-3">${PROVEEDORES.map(p => `
      <div class="tarjeta proveedor">
        <div class="espacio"><div style="display:flex;gap:12px;align-items:center;min-width:0"><span class="logo" style="background:${p.color}"><i data-lucide="${p.ico}"></i></span><div style="min-width:0"><h2>${p.n}</h2><p class="pequeno tenue mono" style="overflow-wrap:anywhere">${p.sub}</p></div></div>${pastilla(p.estado, 'ok', 'circle-check')}</div>
        <div class="medidor"><div class="espacio"><span>${p.uso} TB de ${p.cap} TB</span><span>${p.obj} objetos</span></div><div class="barra"><span style="width:${p.uso / p.cap * 100}%"></span></div></div>
        <dl class="dl" style="grid-template-columns:minmax(96px,max-content) minmax(0,1fr)">${p.datos.map(([a, b]) => `<dt>${a}</dt><dd class="pequeno">${b}</dd>`).join('')}<dt>Latencia p95</dt><dd class="pequeno">${p.lat}</dd></dl>
        <div class="fila-btn"><button class="btn sec chico" type="button" data-probar="${p.k}"><i data-lucide="plug-zap"></i>Probar conexión</button><button class="btn fantasma chico" type="button" data-toast="Configurar ${p.n}: requiere elevación de «Administrador de almacenamiento»">Configurar</button></div>
        <div data-resultado="${p.k}"></div>
      </div>`).join('')}</div>
    <div class="aviso-banda info" style="margin-top:16px"><i data-lucide="info"></i><div>El SGDI habla con cada proveedor por un <b>adaptador</b> con la misma interfaz (guardar, leer, borrar, verificar). Agregar un proveedor nuevo, como Azure Blob o Google Cloud Storage, no cambia el resto del sistema.</div></div>
  </div>
  <div data-panel="alm-reglas" hidden>
    <div class="rejilla r-lateral-der">
      <div class="tarjeta"><div class="tarjeta-cab"><div><h2>Reglas de ubicación</h2><p>Se evalúan en orden; gana la primera que coincide. Las personas no eligen dónde se guarda.</p></div><button class="btn sec chico" type="button" data-toast="Nueva regla en borrador · se prueba en el ambiente de pruebas antes de activarse">Nueva regla</button></div>
        <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Regla</th><th>Condición</th><th>Principal</th><th>Réplica</th><th>Clave maestra</th></tr></thead><tbody>
          ${REGLAS_ALM.map(([c, d, p, r, k]) => `<tr><td class="mono">${c}</td><td>${d}</td><td class="pequeno"><b>${p}</b></td><td class="pequeno">${r}</td><td class="mono pequeno">${k}</td></tr>`).join('')}
        </tbody></table></div>
      </div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>¿Dónde se guardaría?</h2></div>
        <div style="display:grid;gap:12px">
          <label class="campo"><span>Confidencialidad</span><select id="donde-nivel"><option>Público</option><option selected>Interno</option><option>Confidencial</option></select></label>
          <label class="campo"><span>Estado</span><select id="donde-estado"><option>En trámite</option><option>Transferido al archivo central</option></select></label>
          <label class="interruptor">Contiene datos personales sensibles<input type="checkbox" id="donde-sens"></label>
          <div id="donde-res"></div>
        </div>
      </div>
    </div>
  </div>
  <div data-panel="alm-claves" hidden>
    <div class="tarjeta" style="margin-bottom:16px">
      <div class="tarjeta-cab"><div><h2>Cifrado envolvente</h2><p>Cómo se protege cada documento antes de guardarlo</p></div></div>
      <div class="diagrama"><svg viewBox="0 0 900 230" role="img" aria-label="Diagrama: el documento se cifra con una clave de datos única; esa clave se envuelve con una clave maestra que vive en el HSM; el proveedor solo recibe el texto cifrado.">
        <defs><marker id="pf" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto"><path d="M0 0L10 5L0 10z" fill="var(--texto-tenue)"/></marker></defs>
        <g font-size="12" fill="var(--texto)">
          <rect x="10" y="30" width="150" height="70" rx="12" fill="var(--blanco)" stroke="var(--borde)"/><text x="85" y="60" text-anchor="middle" font-weight="700">Documento</text><text x="85" y="80" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">PDF/A · versión 3</text>
          <rect x="230" y="30" width="170" height="70" rx="12" fill="var(--realce)" stroke="var(--azul)"/><text x="315" y="58" text-anchor="middle" font-weight="700">Clave de datos (DEK)</text><text x="315" y="78" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">AES-256 · única por versión</text>
          <rect x="470" y="30" width="170" height="70" rx="12" fill="var(--blanco)" stroke="var(--borde)"/><text x="555" y="58" text-anchor="middle" font-weight="700">Texto cifrado</text><text x="555" y="78" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">AES-256-GCM + etiqueta</text>
          <rect x="710" y="10" width="180" height="110" rx="12" fill="var(--blanco)" stroke="var(--borde)"/><text x="800" y="36" text-anchor="middle" font-weight="700">Proveedor</text><text x="800" y="60" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">SharePoint Online</text><text x="800" y="78" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">Amazon S3</text><text x="800" y="96" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">NAS</text>
          <rect x="230" y="150" width="170" height="64" rx="12" fill="var(--blanco)" stroke="var(--borde)"/><text x="315" y="176" text-anchor="middle" font-weight="700">DEK envuelta</text><text x="315" y="196" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">Se guarda en los metadatos</text>
          <rect x="470" y="150" width="170" height="64" rx="12" fill="var(--ia-fondo)" stroke="var(--ia)"/><text x="555" y="176" text-anchor="middle" font-weight="700">Clave maestra (KEK)</text><text x="555" y="196" text-anchor="middle" fill="var(--texto-tenue)" font-size="11">En HSM · nunca sale</text>
        </g>
        <g stroke="var(--texto-tenue)" stroke-width="1.6" fill="none" marker-end="url(#pf)"><path d="M160 65H226"/><path d="M400 65H466"/><path d="M640 65H706"/><path d="M315 100V146"/><path d="M466 182H404"/></g>
        <g font-size="10.5" fill="var(--texto-tenue)"><text x="193" y="56" text-anchor="middle">cifra</text><text x="433" y="56" text-anchor="middle">produce</text><text x="673" y="56" text-anchor="middle">guarda</text><text x="435" y="174" text-anchor="middle">envuelve</text></g>
      </svg></div>
      <div class="rejilla r-4" style="margin-top:12px">
        ${[['Una clave por versión', 'Si una clave se compromete, solo expone una versión de un documento.'], ['Rotación sin re-cifrar', 'Rotar la clave maestra solo re-envuelve las DEK; el contenido no se toca.'], ['Borrado criptográfico', 'Eliminar es destruir la DEK: el texto cifrado queda ilegible en todas las copias.'], ['Doble control', 'Destruir o exportar una clave maestra exige dos personas y queda en la bitácora.']].map(([t, d]) => `<div class="tarjeta plana"><h3>${t}</h3><p class="pequeno suave" style="margin-top:4px">${d}</p></div>`).join('')}
      </div>
    </div>
    <div class="tarjeta"><div class="tarjeta-cab"><div><h2>Claves maestras</h2><p>Ningún administrador puede ver ni exportar el material de las claves</p></div><button class="btn sec chico" type="button" data-toast="Requiere elevación «Administrador de claves» con dos aprobaciones" data-toast-tipo="aviso"><i data-lucide="key-round"></i>Nueva clave</button></div>
      <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Clave</th><th>Ubicación</th><th>Algoritmo</th><th>DEK envueltas</th><th>Rotó</th><th>Próxima</th><th>Estado</th></tr></thead><tbody>
        ${[['kek-confidencial-v2', 'Azure Key Vault Managed HSM', 'RSA-OAEP-3072', '214.880', '01/06/2026', '01/06/2027', 'Activa'], ['kek-sensible-v1', 'HSM local (FIPS 140-3 nivel 3)', 'AES-256-KW', '38.410', '15/03/2026', '15/03/2027', 'Activa'], ['kek-interno-v3', 'Azure Key Vault Managed HSM', 'RSA-OAEP-3072', '41.220 hoy', '28/11/2026', '28/11/2027', 'Activa'], ['kek-interno-v2', 'Azure Key Vault Managed HSM', 'RSA-OAEP-3072', '0', '—', '—', 'Retirada (solo descifra)'], ['kek-bitacora-v2', 'AWS KMS (clave de cliente)', 'AES-256-GCM', '7.932', '01/09/2026', '01/09/2027', 'Activa'], ['kek-archivo-v1', 'AWS KMS (clave de cliente)', 'AES-256-GCM', '612.400', '10/01/2026', '10/01/2027', 'Activa']].map(([n, u, a, d, r, p, e]) => `<tr><td class="mono"><b>${n}</b></td><td class="pequeno">${u}</td><td class="mono pequeno">${a}</td><td class="num">${d}</td><td class="num pequeno">${r}</td><td class="num pequeno">${p}</td><td>${pastilla(e, e === 'Activa' ? 'ok' : '')}</td></tr>`).join('')}
      </tbody></table></div>
      <p class="pequeno tenue" style="margin-top:10px">En tránsito: TLS 1.3 hacia los proveedores y los navegadores; SMB 3.1.1 cifrado hacia el NAS. El índice de búsqueda se cifra con su propia clave y aplica los mismos permisos.</p>
    </div>
  </div>
  <div data-panel="alm-mig" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Mover la serie TH-02 de SharePoint al NAS</h2><p>MIG-2026-004 · por cambio de la regla ALM-02 · iniciado por S. Mena con elevación CHG-2288</p></div>${pastilla('En curso', 'info', 'loader')}</div>
    <div class="espacio pequeno"><span>14.612 de 21.480 objetos</span><b class="num">68 %</b></div><div class="barra" style="margin:6px 0 16px"><span style="width:68%"></span></div>
    <div class="proceso">
      <div><i data-lucide="circle-check" style="color:var(--ok)"></i>Se copia el texto cifrado tal cual; el contenido nunca se descifra durante el traslado<span class="estado pastilla ok">Sí</span></div>
      <div><i data-lucide="circle-check" style="color:var(--ok)"></i>Hash del texto cifrado verificado en origen y destino<span class="estado pastilla ok">14.612 / 14.612</span></div>
      <div><i data-lucide="circle-check" style="color:var(--ok)"></i>Claves re-envueltas con kek-sensible-v1<span class="estado pastilla ok">Sin descifrar el contenido</span></div>
      <div><i data-lucide="clock" style="color:var(--aviso)"></i>El origen se borra solo después de verificar el destino y su réplica<span class="estado pastilla aviso">Pendiente</span></div>
    </div>
    <div class="fila-btn" style="margin-top:14px"><button class="btn sec chico" type="button" data-toast="Migración en pausa; se reanuda donde quedó" data-toast-tipo="aviso"><i data-lucide="pause"></i>Pausar</button><button class="btn sec chico" type="button" data-toast="Informe de la migración exportado"><i data-lucide="file-text"></i>Informe</button></div>
  </div>
  <div data-panel="alm-salud" hidden>
    <div class="rejilla r-2">
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Últimas 24 horas</h2></div><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Proveedor</th><th>Operaciones</th><th>Errores</th><th>p95</th><th>Disponibilidad (30 d)</th></tr></thead><tbody>
        <tr><td>SharePoint Online</td><td class="num">84.120</td><td class="num">12 (reintentados)</td><td class="num">180 ms</td><td class="num">99,97 %</td></tr>
        <tr><td>Amazon S3</td><td class="num">131.904</td><td class="num">0</td><td class="num">95 ms</td><td class="num">100 %</td></tr>
        <tr><td>NAS corporativo</td><td class="num">40.288</td><td class="num">0</td><td class="num">12 ms</td><td class="num">99,92 %</td></tr>
      </tbody></table></div><p class="pequeno tenue" style="margin-top:10px">Si SharePoint limita las solicitudes, el SGDI espera y reintenta sin perder escrituras (cola persistente).</p></div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Pruebas de restauración</h2></div><div class="lista">
        <div><span class="ico-c ok"><i data-lucide="life-buoy"></i></span><div class="txt"><b>Restauración completa desde S3 Object Lock</b><small>14/09/2026 · 2 h 40 min · 0 errores · simulacro anti-ransomware</small></div></div>
        <div><span class="ico-c ok"><i data-lucide="life-buoy"></i></span><div class="txt"><b>Restauración de una serie desde instantánea del NAS</b><small>02/11/2026 · 11 min · 0 errores</small></div></div>
        <div><span class="ico-c aviso"><i data-lucide="calendar"></i></span><div class="txt"><b>Próxima: conmutación de SharePoint a la réplica S3</b><small>Programada para el 12/12/2026</small></div></div>
      </div></div>
    </div>
  </div>`,
  init() {
    $$('[data-probar]').forEach(b => b.addEventListener('click', async () => {
      const k = b.dataset.probar, r = $(`[data-resultado="${k}"]`);
      const pasos = { sp: ['Resolver y abrir TLS 1.3', 'Autenticar con certificado (Sites.Selected)', 'Escribir objeto de prueba cifrado', 'Leer y comparar hash', 'Borrar objeto de prueba'], s3: ['Asumir rol IAM por OIDC', 'Comprobar Object Lock y versionado', 'Escribir objeto de prueba cifrado', 'Leer y comparar hash', 'Comprobar acceso público bloqueado'], nas: ['Kerberos con gMSA', 'Negociar SMB 3.1.1 cifrado', 'Escribir objeto de prueba cifrado', 'Leer y comparar hash', 'Comprobar instantáneas WORM'] }[k];
      r.innerHTML = '<div class="proceso"></div>'; const cont = $('.proceso', r);
      for (const p of pasos) { const d = document.createElement('div'); d.innerHTML = `<span class="giro"></span>${p}`; cont.appendChild(d); await esperar(280); d.innerHTML = `<i data-lucide="circle-check" style="color:var(--ok)"></i>${p}`; iconos(); }
      tostada('Conexión verificada. Prueba registrada en la bitácora.', 'ok');
    }));
    const donde = () => {
      const n = $('#donde-nivel').value, e = $('#donde-estado').value, s = $('#donde-sens').checked;
      const r = s ? REGLAS_ALM[1] : n === 'Confidencial' ? REGLAS_ALM[0] : e.startsWith('Transferido') ? REGLAS_ALM[4] : REGLAS_ALM[2];
      $('#donde-res').innerHTML = `<div class="aviso-banda ok pequeno"><i data-lucide="map-pin"></i><div>Regla <b>${r[0]}</b>: principal en <b>${r[2]}</b>, réplica en ${r[3]}, DEK envuelta con <span class="mono">${r[4]}</span>.</div></div>`; iconos();
    };
    ['#donde-nivel', '#donde-estado', '#donde-sens'].forEach(s => $(s).addEventListener('change', donde)); donde();
    $('#btn-agregar-prov').addEventListener('click', () => dialogo({ titulo: 'Agregar proveedor de almacenamiento', sub: 'Requiere la elevación «Administrador de almacenamiento»',
      cuerpo: `<div class="seg" data-libre><button type="button" aria-pressed="false">SharePoint Online</button><button type="button" aria-pressed="true">S3 o compatible</button><button type="button" aria-pressed="false">NAS (SMB/NFS)</button></div>
        <div class="rejilla-campos"><label class="campo"><span>Nombre</span><input value="S3 · réplica Europa"></label><label class="campo"><span>Punto de conexión</span><input class="mono" value="https://s3.eu-west-1.amazonaws.com"></label><label class="campo"><span>Bucket</span><input class="mono" value="sgdi-replica-eu"></label><label class="campo"><span>Autenticación</span><select><option>Rol IAM por OIDC (recomendado)</option><option>Clave de acceso en Key Vault</option></select></label></div>
        <label class="interruptor">Exigir Object Lock en modo cumplimiento<input type="checkbox" checked></label><label class="interruptor">Exigir versionado y bloqueo de acceso público<input type="checkbox" checked></label>
        <div class="aviso-banda info pequeno"><i data-lucide="info"></i><div>El SGDI cifra siempre antes de escribir, sin importar el proveedor. Las credenciales se guardan en Key Vault, nunca en la base de datos.</div></div>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Proveedor creado en estado «Pruebas»; se activa tras la prueba de conexión y la aprobación del oficial de seguridad" data-toast-tipo="ok">Crear</button>' }));
  }
};

V.parametros = {
  migas: 'Administración|Parametrización', hu: 'EP-18 · EP-14',
  html: `
  ${cab('Administración funcional · sin programar', 'Parametrización', 'Metadatos, plantillas, flujos y consecutivos. Todo cambio se versiona, se prueba en el ambiente de pruebas y se promueve con aprobación.', ['HU-ADM-001…004', 'HU-FLU-001', 'HU-CON-003', 'HU-INN-005'])}
  <div style="margin-bottom:16px">${pest('par', [['flujos', 'Flujos de trabajo'], ['meta', 'Metadatos'], ['plant', 'Plantillas'], ['cons', 'Consecutivos y calendario'], ['amb', 'Ambientes']])}</div>
  <div data-panel="par-flujos">
    <div class="tarjeta" style="margin-bottom:16px">
      <div class="tarjeta-cab"><div><h2>Flujo «Contratos con clientes» · v7</h2><p>Serie LEG-02 · publicado el 28/11/2026 · los trámites en curso siguen con la versión con que empezaron</p></div><div class="fila-btn"><button class="btn sec chico" type="button" data-toast="Simulación: 3 caminos posibles, ninguno sin salida" data-toast-tipo="ok"><i data-lucide="flask-conical"></i>Simular</button><button class="btn chico" type="button" data-toast="Versión 8 en borrador"><i data-lucide="git-branch-plus"></i>Editar como v8</button></div></div>
      <div class="lienzo-flujo"><div class="flujo">
        ${[['file-pen-line', 'Elaboración', 'Colaborador · 3 días'], ['eye', 'Revisión legal', 'Jefatura Legal · 2 días'], ['calculator', 'Visto bueno financiero', 'Si monto > US$50 000']].map(([i, t, s], n) => `${n ? '<span class="flecha"></span>' : ''}<button class="nodo" type="button" aria-pressed="${n === 1}" data-nodo="${t}"><b><i data-lucide="${i}"></i>${t}</b><small>${s}</small></button>`).join('')}
        <span class="flecha"></span>
        <div class="paralelo"><button class="nodo" type="button" aria-pressed="false" data-nodo="Firma Empresa"><b><i data-lucide="pen-tool"></i>Firma Empresa</b><small>En paralelo</small></button><button class="nodo" type="button" aria-pressed="false" data-nodo="Firma del cliente"><b><i data-lucide="pen-tool"></i>Firma del cliente</b><small>Firma externa</small></button></div>
        <span class="flecha"></span>
        ${[['stamp', 'Contrafirma', 'Gerencia · si > US$100 000'], ['send', 'Notificación', 'A las partes'], ['archive', 'Archivo', 'Cierra el expediente']].map(([i, t, s], n) => `${n ? '<span class="flecha"></span>' : ''}<button class="nodo" type="button" aria-pressed="false" data-nodo="${t}"><b><i data-lucide="${i}"></i>${t}</b><small>${s}</small></button>`).join('')}
      </div></div>
    </div>
    <div class="tarjeta" id="nodo-prop"></div>
  </div>
  <div data-panel="par-meta" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Esquema de metadatos · v6</h2><p>Mínimos de ISO 23081 / ISO 15489 más los propios de la Empresa</p></div><button class="btn sec chico" type="button" data-toast="Nuevo campo en borrador">Nuevo campo</button></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Campo</th><th>Tipo</th><th>Obligatorio</th><th>Origen</th><th>Editable</th><th>Se indexa</th></tr></thead><tbody>
      ${[['Identificador', 'UUID', 'Sí', 'Automático', 'No', 'Sí'], ['Serie y tipo documental', 'Catálogo', 'Sí', 'Persona o IA validada', 'Con reclasificación', 'Sí'], ['Asunto', 'Texto', 'Sí', 'Persona o IA validada', 'En borrador', 'Sí'], ['Fecha del documento', 'Fecha', 'Sí', 'Extracción validada', 'En borrador', 'Sí'], ['Remitente / destinatario', 'Directorio', 'Sí', 'Directorio o extracción', 'En borrador', 'Sí'], ['Confidencialidad', 'Catálogo', 'Sí', 'Serie; la IA solo eleva', 'Solo subir', 'Sí'], ['Hash SHA-256', 'Texto', 'Sí', 'Automático', 'No', 'No'], ['Proveedor y clave', 'Referencia', 'Sí', 'Política de almacenamiento', 'No', 'No'], ['Origen del dato', 'Catálogo', 'Sí', 'Automático', 'No', 'No'], ['Monto del contrato', 'Moneda', 'Solo LEG-02', 'Extracción validada', 'En borrador', 'Sí']].map(r => `<tr>${r.map((c, i) => `<td class="${i ? 'pequeno' : ''}">${i ? c : `<b>${c}</b>`}</td>`).join('')}</tr>`).join('')}
    </tbody></table></div>
  </div>
  <div data-panel="par-plant" class="tarjeta" hidden>
    <div class="tarjeta-cab"><h2>Plantillas</h2><button class="btn sec chico" type="button" data-toast="Editor de plantillas (simulado)">Nueva plantilla</button></div>
    <div class="rejilla r-3">${[['Carta', 'LEG-CAR-{####}-{AAAA}', 'Firma visible abajo a la derecha'], ['Memorando', '{ÁREA}-MEM-{####}-{AAAA}', 'Sin firma visible'], ['Contrato', 'LEG-CON-{####}-{AAAA}', 'Firmas de ambas partes + contrafirma'], ['Acta', 'GG-ACT-{###}-{AAAA}', 'Firmas en serie'], ['Acuse de recibo', 'REC-{AAAA}-{#####}', 'Sello electrónico de la Empresa'], ['Acta de eliminación', 'ELM-{AAAA}-{###}', 'Generada por el sistema']].map(([n, c, f]) => `<div class="tarjeta plana"><h3>${n}</h3><p class="mono pequeno" style="margin:6px 0">${c}</p><p class="pequeno tenue">${f}</p></div>`).join('')}</div>
  </div>
  <div data-panel="par-cons" class="tarjeta" hidden>
    <div class="rejilla r-2">
      <div><h2 style="margin-bottom:10px">Consecutivos</h2><dl class="dl"><dt>Reinicio</dt><dd>Anual, el 1 de enero</dd><dt>Alcance</dt><dd>Por tipo documental y área</dd><dt>Garantía</dt><dd>Irrepetible: se asigna en una transacción y nunca se reutiliza</dd></dl></div>
      <div><h2 style="margin-bottom:10px">Calendario laboral</h2><dl class="dl"><dt>Feriados 2026</dt><dd>12 cargados</dd><dt>Cierre colectivo</dt><dd>24/12/2026 – 01/01/2027</dd><dt>Plazos</dt><dd>En días hábiles salvo que el flujo diga lo contrario</dd><dt>Hora</dt><dd>NTP con alerta si la deriva supera 500 ms</dd></dl></div>
    </div>
  </div>
  <div data-panel="par-amb" class="tarjeta" hidden>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Ambiente</th><th>Versión</th><th>Datos</th><th>Almacenamiento</th><th>Último pase</th></tr></thead><tbody>
      <tr><td><b>Producción</b></td><td class="mono">2026.11.3</td><td>Reales</td><td class="pequeno">SharePoint, S3 y NAS de producción</td><td class="pequeno">26/11 · aprobó Comité de Cambios</td></tr>
      <tr><td><b>Pruebas</b></td><td class="mono">2026.12.0-rc2</td><td>Anonimizados</td><td class="pequeno">S3 de pruebas, claves propias</td><td class="pequeno">27/11</td></tr>
      <tr><td><b>Capacitación</b></td><td class="mono">2026.11.3</td><td>Ficticios, reiniciables</td><td class="pequeno">Almacenamiento local cifrado</td><td class="pequeno">26/11</td></tr>
      <tr><td><b>Desarrollo</b></td><td class="mono">main</td><td>Ficticios</td><td class="pequeno">Emulador S3 (MinIO)</td><td class="pequeno">Continuo</td></tr>
    </tbody></table></div>
  </div>`,
  init() {
    const props = {
      'Elaboración': ['Colaborador productor del área', '3 días hábiles', 'Recordatorio al día 2', '—'], 'Revisión legal': ['Jefatura de área (Legal)', '2 días hábiles', 'Escala a Gerencia al vencer', 'Devolver con observaciones obligatorias'], 'Visto bueno financiero': ['Jefatura de Finanzas', '2 días hábiles', 'Escala a Gerencia', 'Condición: monto > US$50 000'],
      'Firma Empresa': ['Representante legal', '2 días hábiles', 'Recordatorio diario', 'PAdES-LT · reautenticación'], 'Firma del cliente': ['Firmante externo', '5 días hábiles', 'Recordatorio al día 3', 'Firma digital validada al recibir'], 'Contrafirma': ['Gerencia General', '1 día hábil', 'Escala al delegado', 'Condición: monto > US$100 000'], 'Notificación': ['Sistema', 'Inmediata', '—', 'Constancia sellada de envío'], 'Archivo': ['Sistema', 'Inmediata', '—', 'Cierra el expediente y firma el índice final']
    };
    const pintar = n => { const [r, p, e, c] = props[n]; $('#nodo-prop').innerHTML = `<div class="tarjeta-cab"><h2>Paso: ${n}</h2>${pastilla('v7')}</div><div class="rejilla-campos"><label class="campo"><span>Responsable</span><input value="${r}"></label><label class="campo"><span>Plazo</span><input value="${p}"></label><label class="campo"><span>Al vencer</span><input value="${e}"></label><label class="campo"><span>Reglas</span><input value="${c}"></label></div>`; };
    $$('[data-nodo]').forEach(b => b.addEventListener('click', () => { $$('[data-nodo]').forEach(x => x.setAttribute('aria-pressed', x === b)); pintar(b.dataset.nodo); }));
    pintar('Revisión legal');
  }
};

V.integraciones = {
  migas: 'Administración|Integraciones y API', hu: 'EP-16 · EP-21',
  html: `
  ${cab('Interoperabilidad · API primero', 'Integraciones y API', 'API REST documentada con OpenAPI, protegida con OAuth 2.0 y Entra ID. Toda llamada aplica los mismos permisos que la interfaz y queda en la bitácora.', ['HU-INT-001…005', 'HU-INN-004'], `<button class="btn sec" type="button" data-toast="Especificación OpenAPI 3.1 (simulado)"><i data-lucide="file-json"></i>Ver OpenAPI</button>`)}
  <div style="margin-bottom:16px">${pest('int', [['apps', 'Aplicaciones'], ['hooks', 'Webhooks'], ['con', 'Conectores']])}</div>
  <div data-panel="int-apps" class="tarjeta">
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Aplicación</th><th>Tipo de acceso</th><th>Alcances</th><th>Límite</th><th>Llamadas (24 h)</th><th>Estado</th></tr></thead><tbody>
      ${[['ERP corporativo', 'Identidad administrada', 'documentos.capturar · serie FIN-01', '600/min', '18.204', 'Activa'], ['Portal de clientes', 'OAuth 2.0 · credenciales de cliente con certificado', 'documentos.recibir · verificar', '300/min', '2.118', 'Activa'], ['Mesa de ayuda (Soporte 360°)', 'OAuth 2.0', 'expedientes.consultar', '120/min', '402', 'Activa'], ['Script de migración 2025', 'Secreto de cliente', 'documentos.*', '—', '0', 'Revocada']].map(([n, t, a, l, c, e]) => `<tr><td><b>${n}</b></td><td class="pequeno">${t}</td><td class="mono pequeno">${a}</td><td class="num">${l}</td><td class="num">${c}</td><td>${pastilla(e, e === 'Activa' ? 'ok' : '')}</td></tr>`).join('')}
    </tbody></table></div>
    <p class="pequeno tenue" style="margin-top:10px">Sin secretos compartidos para integraciones nuevas: identidades administradas o certificados guardados en Key Vault.</p>
  </div>
  <div data-panel="int-hooks" class="tarjeta" hidden>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Evento</th><th>Destino</th><th>Firma</th><th>Entregas (24 h)</th><th>Fallidas</th></tr></thead><tbody>
      ${[['documento.firmado', 'https://erp.empresa.local/hooks/sgdi', 'HMAC-SHA256', '412', '0'], ['expediente.cerrado', 'https://mesa.empresa.com/api/hooks', 'HMAC-SHA256', '38', '1 (reintentando)'], ['transferencia.aceptada', 'https://bi.empresa.local/ingesta', 'HMAC-SHA256', '2', '0']].map(r => `<tr>${r.map((c, i) => `<td class="${i === 0 || i === 1 ? 'mono pequeno' : 'pequeno'}">${c}</td>`).join('')}</tr>`).join('')}
    </tbody></table></div>
    <p class="pequeno tenue" style="margin-top:10px">Los webhooks llevan solo identificadores y metadatos mínimos; nunca contenido de documentos.</p>
  </div>
  <div data-panel="int-con" hidden><div class="rejilla r-3">
    ${[['mail', 'Outlook y Exchange', 'Guardar correos y adjuntos como documentos de archivo con sus encabezados', 'Activo'], ['message-square', 'Microsoft Teams', 'Notificaciones y aprobaciones desde Teams', 'Activo'], ['pen-tool', 'Firma digital', 'Componentes oficiales de firma, OCSP/CRL y TSA', 'Activo'], ['receipt', 'Facturación electrónica', 'Captura automática de comprobantes XML y PDF', 'Activo'], ['shield', 'Microsoft Purview', 'Etiquetas de confidencialidad coherentes con M365', 'En pruebas'], ['radar', 'SIEM', 'Envío de la bitácora a Sentinel o syslog CEF', 'Activo']].map(([i, n, d, e]) => `<div class="tarjeta"><div class="espacio"><span class="ico-c"><i data-lucide="${i}"></i></span>${pastilla(e, e === 'Activo' ? 'ok' : 'aviso')}</div><h3 style="margin-top:10px">${n}</h3><p class="pequeno suave" style="margin-top:4px">${d}</p></div>`).join('')}
  </div></div>`
};

V.reportes = {
  migas: 'Administración|Reportes', hu: 'EP-17',
  html: `
  ${cab('Reportes y estadísticas', 'Reportes', 'Indicadores de gestión, cumplimiento y seguridad. Todos se filtran por área, serie y periodo, y se exportan firmados.', ['HU-REP-001…003', 'HU-INN-006', 'HU-INN-009'], `<button class="btn sec" type="button" data-toast="Tablero exportado a PDF firmado"><i data-lucide="download"></i>Exportar</button>`)}
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="files"></i>Documentos registrados (año)</span><span class="val">41.880</span><small>+18 % frente a 2025</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="timer"></i>Trámites a tiempo</span><span class="val">94 %</span><small>Meta: 90 %</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="leaf"></i>Papel evitado</span><span class="val">312 mil</span><small>hojas en 2026</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="key-round"></i>Accesos sin uso</span><span class="val">58</span><small>Revocar en la recertificación</small></div>
  </div>
  <div class="rejilla r-2">
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Tiempo medio de trámite por área</h2><span class="pequeno tenue">Días hábiles · noviembre</span></div>
      ${[['Legal', 3.2, 5], ['Finanzas', 1.8, 3], ['Compras', 4.6, 5], ['Talento Humano', 2.1, 4], ['Gerencia General', 1.2, 2]].map(([a, v, m]) => `<div style="margin-bottom:10px"><div class="espacio pequeno"><span>${a}</span><span class="num"><b>${v.toString().replace('.', ',')}</b> <span class="tenue">/ meta ${m}</span></span></div><div class="barra ${v / m > .85 ? 'aviso' : 'ok'}"><span style="width:${v / 6 * 100}%"></span></div></div>`).join('')}
    </div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Reportes oficiales</h2></div><div class="lista">
      ${[['Inventario documental por serie', 'ISAD-G · PDF/A firmado y CSV'], ['Tablas de retención vigentes', 'Por área, con su aprobación'], ['Actas de eliminación del año', '7 actas · 18.230 documentos'], ['Accesos y privilegios vigentes', 'Para auditoría interna y externa'], ['Cumplimiento de cifrado e integridad', 'Objetos, claves, verificaciones'], ['Uso de IA y decisiones asistidas', 'ISO/IEC 42001']].map(([t, d]) => `<div><span class="ico-c"><i data-lucide="file-bar-chart"></i></span><div class="txt"><b>${t}</b><small>${d}</small></div><button class="btn sec chico" type="button" data-toast="Reporte «${t}» generado y firmado" data-toast-tipo="ok">Generar</button></div>`).join('')}
    </div></div>
  </div>`
};
