/* ═════ Seguridad: usuarios, roles y privilegios, bitácora, gobernanza de IA ═════ */

/* ─────────── USUARIOS ─────────── */
const USUARIOS = [
  { id: 'avargas', n: 'Ana Lucía Vargas Rojas', c: 'avargas@empresa.com', a: 'Legal', p: 'Abogada', roles: [['Colaborador productor', 'Por puesto', 'Permanente']], e: 'Activo', o: 'Entra ID', mfa: 'Passkey + Authenticator', u: 'Hoy 10:42', r: 'Bajo', disp: 'Laptop EMP-LT-0418 (administrada)' },
  { id: 'cjimenez', n: 'Carlos Jiménez Mora', c: 'cjimenez@empresa.com', a: 'Legal', p: 'Jefe de Legal', roles: [['Jefatura de área', 'Por puesto', 'Permanente'], ['Firmante delegado (Gerencia)', 'Delegación', 'Hasta 31/12/2026']], e: 'Activo', o: 'Entra ID', mfa: 'Llave FIDO2', u: 'Hoy 10:21', r: 'Bajo', disp: 'Laptop EMP-LT-0102 (administrada)' },
  { id: 'msolis', n: 'María Fernanda Solís', c: 'msolis@empresa.com', a: 'Gestión Documental', p: 'Gestora documental', roles: [['Gestor documental', 'Por puesto', 'Permanente']], e: 'Activo', o: 'Entra ID', mfa: 'Passkey', u: 'Hoy 09:58', r: 'Bajo', disp: 'Escritorio EMP-PC-0233 (administrado)' },
  { id: 'daraya', n: 'Diego Araya Brenes', c: 'daraya@empresa.com', a: 'Seguridad de la Información', p: 'Oficial de seguridad', roles: [['Oficial de seguridad', 'Por puesto', 'Permanente'], ['Administrador de claves', 'Elegible (JIT)', 'Con aprobación']], e: 'Activo', o: 'Entra ID', mfa: 'Llave FIDO2', u: 'Hoy 08:30', r: 'Bajo', disp: 'Laptop EMP-LT-0007 (administrada)' },
  { id: 'smena', n: 'Sofía Mena Quesada', c: 'smena@empresa.com', a: 'Tecnología', p: 'Administradora de plataforma', roles: [['Administrador de plataforma', 'Elegible (JIT)', 'Máx. 4 h'], ['Administrador de almacenamiento', 'Elevación activa', 'Vence en 1:42']], e: 'Activo', o: 'Entra ID', mfa: 'Llave FIDO2', u: 'Hoy 10:05', r: 'Medio', disp: 'Estación de administración EMP-PAW-02', priv: true },
  { id: 'murena', n: 'Lic. Marco Ureña', c: 'murena@empresa.com', a: 'Auditoría Interna', p: 'Auditor', roles: [['Auditor (solo lectura)', 'Acceso temporal', 'Hasta 15/12/2026']], e: 'Activo', o: 'Entra ID', mfa: 'Authenticator', u: 'Ayer 16:40', r: 'Bajo', disp: 'Laptop EMP-LT-0390 (administrada)' },
  { id: 'lperez', n: 'Laura Pérez Solano', c: 'lperez@empresa.com', a: 'Finanzas', p: 'Analista financiera', roles: [['Colaborador productor', 'Por puesto', 'Permanente']], e: 'Activo', o: 'Entra ID', mfa: 'Authenticator', u: 'Hoy 10:31', r: 'Alto', disp: 'Laptop EMP-LT-0277 (administrada)' },
  { id: 'rcastro', n: 'Roberto Castro Mora', c: 'rcastro@empresa.com', a: 'Compras', p: 'Comprador', roles: [['Colaborador productor', 'Por puesto', 'Permanente']], e: 'Bloqueado', o: 'Entra ID', mfa: 'Authenticator', u: 'Hoy 07:02 (fallido)', r: 'Alto', disp: 'Desconocido · 186.15.x.x' },
  { id: 'jgarcia', n: 'Juan García (Auditores Externos S.A.)', c: 'jgarcia@auditext.com', a: 'Externo', p: 'Auditor externo', roles: [['Auditor (solo lectura)', 'Invitado', 'Hasta 20/12/2026']], e: 'Activo', o: 'Invitado B2B', mfa: 'Authenticator', u: 'Ayer 11:12', r: 'Medio', disp: 'Navegador no administrado (solo visor)' },
  { id: 'ebrenes', n: 'Elena Brenes Vargas', c: 'ebrenes@empresa.com', a: 'Compras', p: 'Ex jefa de Compras', roles: [], e: 'Baja', o: 'Entra ID', mfa: '—', u: '25/11/2026', r: '—', disp: '—' }
];
const estadoPast = e => pastilla(e, { Activo: 'ok', Bloqueado: 'error', Baja: '', Suspendido: 'aviso' }[e]);
const riesgoPast = r => r === '—' ? '<span class="tenue">—</span>' : pastilla(r, { Bajo: 'ok', Medio: 'aviso', Alto: 'error' }[r]);

function cajonUsuario(id) {
  const u = USUARIOS.find(x => x.id === id);
  abrirCajon(u.n, `${u.p} · ${u.a} · ${u.c}`, `
    <div class="fila-btn">${estadoPast(u.e)}${pastilla(u.o, 'info')}${u.priv ? pastilla('Cuenta con privilegios', 'aviso', 'shield-alert') : ''}</div>
    <section><span class="etiqueta">Roles asignados</span>
      ${u.roles.length ? `<div class="tabla-envoltura" style="margin:0;padding:0"><table class="tabla"><thead><tr><th>Rol</th><th>Origen</th><th>Vigencia</th></tr></thead><tbody>${u.roles.map(([r, o, v]) => `<tr><td><b>${r}</b></td><td>${o.includes('JIT') || o.includes('Elevación') ? pastilla(o, 'aviso') : o}</td><td class="pequeno">${v}</td></tr>`).join('')}</tbody></table></div>` : '<p class="pequeno tenue">Sin roles: acceso retirado al registrarse la baja.</p>'}
    </section>
    <section><span class="etiqueta">Privilegios efectivos (resumen)</span>
      <dl class="dl"><dt>Áreas</dt><dd>${u.a}${u.id === 'avargas' ? ' + Finanzas (temporal hasta 29/11)' : ''}</dd><dt>Confidencialidad máx.</dt><dd>${u.priv ? 'Ninguna: administra sin leer contenido' : u.a === 'Legal' ? 'Confidencial (solo su área)' : 'Interno'}</dd><dt>Puede firmar</dt><dd>${/Jefatura|Firmante/.test(u.roles.join()) ? 'Sí' : u.roles.length ? 'Sí, documentos propios' : 'No'}</dd><dt>Puede descargar</dt><dd>${u.o === 'Invitado B2B' ? 'No (solo visor con marca de agua)' : 'Según cada objeto'}</dd></dl>
      <button class="btn sec chico" type="button" data-cerrar-cajon onclick="location.hash='roles';setTimeout(()=>document.querySelector('[data-grupo=rol] [data-t=sim]')?.click(),80)"><i data-lucide="flask-conical"></i>Probar un acceso de esta persona</button>
    </section>
    <section><span class="etiqueta">Autenticación</span>
      <dl class="dl"><dt>Métodos</dt><dd>${u.mfa}</dd><dt>Resistente a phishing</dt><dd>${/FIDO2|Passkey/.test(u.mfa) ? 'Sí' : 'No · se pedirá registrar una passkey'}</dd><dt>Último acceso</dt><dd>${u.u}</dd><dt>Dispositivo</dt><dd>${u.disp}</dd><dt>Riesgo de identidad</dt><dd>${riesgoPast(u.r)}</dd></dl>
    </section>
    <section><span class="etiqueta">Actividad reciente (bitácora)</span>
      <ol class="linea-tiempo">
        ${u.id === 'lperez' ? '<li><b>64 descargas en 8 minutos · bloqueado por DLP</b><small>Hoy 10:31 · alerta ALR-0912 abierta</small></li>' : ''}
        ${u.id === 'rcastro' ? '<li><b>5 inicios de sesión fallidos · cuenta bloqueada</b><small>Hoy 07:02 · IP fuera de Costa Rica</small></li>' : ''}
        <li><b>Visualizó LEG-CAR-0412-2026</b><small>Hoy 10:42 · permitido · POL-01</small></li>
        <li><b>Inició sesión con passkey</b><small>Hoy 08:01 · dispositivo administrado</small></li>
      </ol>
      <a class="pequeno" href="#bitacora" data-cerrar-cajon>Ver toda su actividad en la bitácora</a>
    </section>
    <section><span class="etiqueta">Acciones</span>
      <div class="fila-btn">
        <button class="btn sec chico" type="button" data-toast="Sesiones cerradas en todos los dispositivos de ${u.n}" data-toast-tipo="ok"><i data-lucide="log-out"></i>Cerrar sesiones</button>
        <button class="btn sec chico" type="button" data-toast="Se pedirá un nuevo segundo factor en el próximo inicio"><i data-lucide="smartphone"></i>Exigir nuevo MFA</button>
        <button class="btn sec chico" type="button" data-toast="Tareas pendientes listas para reasignar a la jefatura"><i data-lucide="arrow-right-left"></i>Reasignar tareas</button>
        ${u.e === 'Bloqueado' ? `<button class="btn chico" type="button" data-toast="Cuenta desbloqueada; se exige cambio de factor" data-toast-tipo="ok"><i data-lucide="unlock"></i>Desbloquear</button>` : `<button class="btn peligro chico" type="button" data-toast="Cuenta suspendida de inmediato. Evento registrado." data-toast-tipo="aviso"><i data-lucide="user-x"></i>Suspender</button>`}
      </div>
    </section>`);
}

V.usuarios = {
  migas: 'Seguridad|Usuarios', hu: 'P-01 · EP-11',
  html: () => `
  ${cab('Identidad y ciclo de vida · P-01', 'Usuarios', 'Identidades sincronizadas con Microsoft Entra ID. Altas, cambios de puesto y bajas siguen un flujo aprobado; la baja suspende el acceso en minutos.', ['HU-ACC-001', 'HU-ACC-002', 'HU-ACC-004', 'HU-ACC-012'], `<button class="btn sec" type="button" data-toast="Sincronización con Entra ID completada: 3 cambios aplicados" data-toast-tipo="ok"><i data-lucide="refresh-cw"></i>Sincronizar</button><button class="btn" type="button" id="btn-alta"><i data-lucide="user-plus"></i>Solicitar alta</button>`)}
  <div class="rejilla r-5" style="margin-bottom:16px">
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="users"></i>Activos</span><span class="val">312</span><small>8 invitados externos</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="fingerprint"></i>Con passkey o FIDO2</span><span class="val">87 %</span><small>100 % de cuentas privilegiadas</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="user-cog"></i>Solicitudes</span><span class="val">4</span><small>Altas, cambios y bajas</small></div>
    <div class="tarjeta kpi urgente"><span class="etq"><i data-lucide="shield-alert"></i>Riesgo alto</span><span class="val">2</span><small>Revisar hoy</small></div>
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="key-round"></i>Admins permanentes</span><span class="val">0</span><small>Solo elegibles por JIT</small></div>
  </div>
  <div class="tarjeta">
    <div class="tarjeta-cab">${pest('usr', [['dir', 'Directorio'], ['sol', 'Solicitudes', 4], ['ses', 'Sesiones activas', 187], ['pol', 'Políticas de autenticación']])}</div>
    <div data-panel="usr-dir">
      <div class="espacio" style="margin-bottom:12px">
        <div class="chips" id="filtro-usr">${['Todos', 'Activo', 'Bloqueado', 'Baja', 'Invitado B2B', 'Con privilegios'].map((x, i) => `<button class="chip" type="button" aria-pressed="${!i}" data-f="${x}">${x}</button>`).join('')}</div>
        <div class="consulta" style="min-width:240px"><i data-lucide="search" style="width:15px;color:var(--icono)"></i><label for="buscar-usr" class="sr">Buscar persona</label><input id="buscar-usr" placeholder="Nombre, correo o área" style="font-family:var(--tipo)"></div>
      </div>
      <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Persona</th><th>Área</th><th>Roles</th><th>Origen</th><th>MFA</th><th>Último acceso</th><th>Riesgo</th><th>Estado</th></tr></thead><tbody id="tabla-usr"></tbody></table></div>
    </div>
    <div data-panel="usr-sol" hidden><div class="lista">
      <div><span class="ico-c ok"><i data-lucide="user-plus"></i></span><div class="txt"><b>Alta · Pablo Rojas Arias · Abogado junior, Legal</b><small>Solicitó Talento Humano el 27/11 · rol inicial: Colaborador productor · ingresa el 02/12</small></div><div class="fila-btn"><button class="btn chico" type="button" data-sol="aprobada">Aprobar</button><button class="btn sec chico" type="button" data-sol="rechazada">Rechazar</button></div></div>
      <div><span class="ico-c"><i data-lucide="arrow-right-left"></i></span><div class="txt"><b>Cambio de puesto · Laura Pérez · Finanzas → Compras</b><small>Se asignan los roles de Compras; los accesos de Finanzas se retiran en 7 días tras el traspaso</small></div><div class="fila-btn"><button class="btn chico" type="button" data-sol="aprobado">Aprobar</button></div></div>
      <div><span class="ico-c error"><i data-lucide="user-minus"></i></span><div class="txt"><b>Baja · Elena Brenes · cese 25/11/2026</b><small>Acceso suspendido en 3 min desde Entra ID · 14 tareas y 2 expedientes por reasignar</small></div><div class="fila-btn"><button class="btn chico" type="button" data-toast="Tareas reasignadas a la nueva jefatura de Compras" data-toast-tipo="ok">Reasignar ahora</button></div></div>
      <div><span class="ico-c aviso"><i data-lucide="clock"></i></span><div class="txt"><b>Prórroga · acceso temporal de Ana Vargas a Finanzas</b><small>Vence el 29/11 · justificación: cierre del contrato con Cliente Norte</small></div><div class="fila-btn"><button class="btn chico" type="button" data-sol="prorrogada">Prorrogar 7 días</button></div></div>
    </div></div>
    <div data-panel="usr-ses" hidden><div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Persona</th><th>Dispositivo</th><th>Ubicación · IP</th><th>Método</th><th>Inicio</th><th>Riesgo</th><th></th></tr></thead><tbody>
      ${[['Ana Lucía Vargas', 'EMP-LT-0418 · Edge · administrado', 'San José · 10.5.12.44', 'Passkey', '08:01', 'Bajo'], ['Sofía Mena', 'EMP-PAW-02 · estación de administración', 'San José · 10.5.1.20', 'FIDO2', '07:55', 'Medio'], ['Laura Pérez', 'EMP-LT-0277 · Chrome · administrado', 'Heredia · 10.5.30.8', 'Authenticator', '09:12', 'Alto'], ['Juan García (invitado)', 'Navegador no administrado', 'Escazú · 200.91.x.x', 'Authenticator', '10:02', 'Medio']].map(([n, d, l, m, i, r]) => `<tr><td><b>${n}</b></td><td class="pequeno">${d}</td><td class="pequeno">${l}</td><td>${m}</td><td class="num">${i}</td><td>${riesgoPast(r)}</td><td><button class="btn sec chico" type="button" data-toast="Sesión cerrada de forma remota" data-toast-tipo="ok">Cerrar</button></td></tr>`).join('')}
    </tbody></table></div></div>
    <div data-panel="usr-pol" hidden><div class="rejilla r-2">
      ${[['fingerprint', 'Segundo factor', ['Obligatorio para todas las cuentas', 'Resistente a phishing (passkey o FIDO2) para cuentas con privilegios', 'SMS y llamadas no permitidos']],
         ['map-pin', 'Acceso condicional', ['Solo dispositivos administrados para contenido Confidencial', 'Países permitidos: Costa Rica y viajes aprobados', 'Riesgo de inicio de sesión alto: bloqueo y aviso']],
         ['timer', 'Sesión', ['Cierre por inactividad: 15 minutos', 'Máximo 3 sesiones simultáneas', 'Reautenticación al firmar, descargar Confidencial o cambiar permisos']],
         ['user-round-cog', 'Cuentas especiales', ['Sin contraseñas locales: todo por Entra ID', '2 cuentas de emergencia, en sobre sellado y monitoreadas', 'Invitados externos: vencen en 30 días como máximo']]
        ].map(([ic, t, l]) => `<div class="tarjeta plana"><div class="tarjeta-cab" style="margin-bottom:8px"><h3 style="display:flex;gap:8px;align-items:center"><i data-lucide="${ic}" style="color:var(--azul)"></i>${t}</h3><button class="btn fantasma chico" type="button" data-toast="Editar política: requiere aprobación del oficial de seguridad y queda versionada">Editar</button></div><div class="lista">${l.map(x => `<div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">${x}</span></div>`).join('')}</div></div>`).join('')}
    </div></div>
  </div>`,
  init() {
    let filtro = 'Todos';
    const pintar = () => {
      const q = ($('#buscar-usr').value || '').toLowerCase();
      $('#tabla-usr').innerHTML = USUARIOS.filter(u => (filtro === 'Todos' || u.e === filtro || u.o === filtro || (filtro === 'Con privilegios' && u.priv)) && (!q || (u.n + u.c + u.a).toLowerCase().includes(q)))
        .map(u => `<tr class="fila-click" tabindex="0" data-usr="${u.id}"><td><div class="doc"><b>${u.n}</b><small>${u.c}</small></div></td><td>${u.a}</td><td class="pequeno">${u.roles.map(r => r[0]).join(', ') || '—'}</td><td class="pequeno">${u.o}</td><td class="pequeno">${u.mfa}</td><td class="pequeno">${u.u}</td><td>${riesgoPast(u.r)}</td><td>${estadoPast(u.e)}</td></tr>`).join('') || '<tr><td colspan="8" class="tenue">Nadie coincide con el filtro.</td></tr>';
      iconos();
    };
    $$('#filtro-usr .chip').forEach(c => c.addEventListener('click', () => { filtro = c.dataset.f; $$('#filtro-usr .chip').forEach(x => x.setAttribute('aria-pressed', x === c)); pintar(); }));
    $('#buscar-usr').addEventListener('input', pintar);
    $('#tabla-usr').addEventListener('click', e => { const f = e.target.closest('[data-usr]'); if (f) cajonUsuario(f.dataset.usr); });
    $('#tabla-usr').addEventListener('keydown', e => { const f = e.target.closest('[data-usr]'); if (f && e.key === 'Enter') cajonUsuario(f.dataset.usr); });
    $$('[data-sol]').forEach(b => b.addEventListener('click', () => { const fila = b.closest('.lista > div'); fila.querySelector('.fila-btn').innerHTML = pastilla(b.dataset.sol[0].toUpperCase() + b.dataset.sol.slice(1), b.dataset.sol === 'rechazada' ? 'error' : 'ok'); tostada('Solicitud ' + b.dataset.sol + '. Evento registrado en la bitácora.', 'ok'); iconos(); }));
    $('#btn-alta').addEventListener('click', () => dialogo({ titulo: 'Solicitar alta de usuario', sub: 'La aprueba la jefatura del área; la identidad se crea en Entra ID',
      cuerpo: `<div class="rejilla-campos"><label class="campo"><span>Nombre completo <em>*</em></span><input value="Pablo Rojas Arias"></label><label class="campo"><span>Correo corporativo <em>*</em></span><input value="projas@empresa.com"></label><label class="campo"><span>Área <em>*</em></span><select><option>Legal</option><option>Finanzas</option><option>Compras</option></select></label><label class="campo"><span>Puesto</span><input value="Abogado junior"></label><label class="campo"><span>Rol inicial <em>*</em></span><select><option>Colaborador productor</option><option>Recepción</option></select></label><label class="campo"><span>Fecha de ingreso</span><input type="date" value="2026-12-02"></label></div><div class="aviso-banda info pequeno"><i data-lucide="info"></i><div>El rol inicial da el mínimo privilegio del puesto. Cualquier acceso adicional se solicita aparte y vence solo.</div></div>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Solicitud enviada a la jefatura de Legal" data-toast-tipo="ok">Enviar solicitud</button>' }));
    pintar();
  }
};

/* ─────────── ROLES Y PRIVILEGIOS ─────────── */
const PERMISOS = [
  ['Documentos', [['doc.ver_metadatos', 'Ver metadatos'], ['doc.visualizar', 'Visualizar'], ['doc.descargar', 'Descargar'], ['doc.imprimir', 'Imprimir'], ['doc.anotar', 'Anotar'], ['doc.crear', 'Crear y capturar'], ['doc.editar', 'Editar borradores'], ['doc.formalizar', 'Formalizar'], ['doc.reclasificar', 'Reclasificar'], ['doc.compartir', 'Compartir con externos']]],
  ['Expedientes', [['exp.abrir', 'Abrir'], ['exp.incorporar', 'Incorporar'], ['exp.desglosar', 'Desglosar'], ['exp.cerrar', 'Cerrar y reabrir'], ['exp.copia_autentica', 'Copia auténtica']]],
  ['Firma', [['fir.firmar', 'Firmar'], ['fir.lote', 'Firmar por lote'], ['fir.contrafirmar', 'Contrafirmar'], ['fir.delegar', 'Delegar firma']]],
  ['Archivo', [['arc.transferir', 'Transferir'], ['arc.prestar', 'Autorizar préstamos'], ['arc.legal_hold', 'Aplicar legal hold'], ['arc.trd', 'Administrar tablas de retención'], ['arc.eliminar_proponer', 'Proponer eliminación'], ['arc.eliminar_aprobar', 'Aprobar eliminación']]],
  ['Seguridad', [['seg.usuarios', 'Gestionar usuarios'], ['seg.asignar_roles', 'Asignar roles'], ['seg.aprobar_accesos', 'Aprobar accesos'], ['seg.politicas', 'Editar políticas'], ['seg.bitacora_ver', 'Consultar bitácora'], ['seg.bitacora_exportar', 'Exportar bitácora']]],
  ['Plataforma', [['pla.almacenamiento', 'Configurar almacenamiento'], ['pla.claves', 'Gestionar claves'], ['pla.integraciones', 'Integraciones y API'], ['pla.parametros', 'Parametrización'], ['pla.ia', 'Gobernanza de IA']]]
];
const CATALOGO = [
  ['Colaborador productor', 'Crea, captura, consulta y firma documentos de su área', 'Su área', 184, 14, 'Bajo', 'v5', 'Gestión Documental', ['doc.ver_metadatos', 'doc.visualizar', 'doc.anotar', 'doc.crear', 'doc.editar', 'doc.formalizar', 'exp.abrir', 'exp.incorporar', 'fir.firmar']],
  ['Recepción', 'Registra la correspondencia recibida y la distribuye', 'Toda la Empresa (solo registro)', 6, 6, 'Bajo', 'v3', 'Gestión Documental', ['doc.ver_metadatos', 'doc.crear', 'doc.formalizar']],
  ['Jefatura de área', 'Aprueba, firma, autoriza accesos y préstamos de su área', 'Su área', 28, 24, 'Medio', 'v4', 'Gerencia General', ['doc.ver_metadatos', 'doc.visualizar', 'doc.descargar', 'doc.imprimir', 'doc.crear', 'doc.formalizar', 'exp.abrir', 'exp.incorporar', 'exp.desglosar', 'exp.cerrar', 'exp.copia_autentica', 'fir.firmar', 'fir.lote', 'fir.delegar', 'arc.prestar', 'seg.aprobar_accesos']],
  ['Gestor documental', 'Cuadro de clasificación, retención, transferencias y preservación', 'Toda la Empresa (metadatos)', 3, 19, 'Alto', 'v3', 'Gerencia General', ['doc.ver_metadatos', 'doc.reclasificar', 'arc.transferir', 'arc.prestar', 'arc.trd', 'arc.eliminar_proponer', 'exp.copia_autentica']],
  ['Auditor (solo lectura)', 'Consulta documentos, expedientes y bitácora sin modificar nada', 'Según el encargo', 4, 6, 'Medio', 'v2', 'Auditoría Interna', ['doc.ver_metadatos', 'doc.visualizar', 'seg.bitacora_ver', 'seg.bitacora_exportar']],
  ['Oficial de seguridad', 'Políticas de acceso, DLP, claves, bitácora e IA', 'Toda la Empresa (sin contenido)', 1, 12, 'Alto', 'v3', 'Gerencia General', ['seg.politicas', 'seg.bitacora_ver', 'seg.bitacora_exportar', 'seg.aprobar_accesos', 'pla.ia', 'arc.legal_hold']],
  ['Administrador de plataforma', 'Configura la plataforma; no lee contenido ni consulta la bitácora', 'Plataforma · solo por JIT', 0, 8, 'Crítico', 'v2', 'Tecnología', ['seg.usuarios', 'seg.asignar_roles', 'pla.integraciones', 'pla.parametros']],
  ['Administrador de almacenamiento', 'Proveedores, reglas de ubicación y migraciones', 'Plataforma · solo por JIT', 0, 3, 'Crítico', 'v1', 'Tecnología', ['pla.almacenamiento']],
  ['Administrador de claves', 'Rotación, revocación y destrucción de claves maestras', 'KMS/HSM · solo por JIT con doble aprobación', 0, 2, 'Crítico', 'v1', 'Seguridad', ['pla.claves']],
  ['Cuenta de servicio · ERP', 'Integración que captura facturas del ERP', 'Serie FIN-01', 1, 3, 'Medio', 'v1', 'Tecnología', ['doc.crear', 'doc.ver_metadatos', 'doc.formalizar']]
];

function cajonRol(i) {
  const [n, d, amb, us, , rie, ver, dueno, perms] = CATALOGO[i];
  abrirCajon(n, d, `
    <div class="fila-btn">${pastilla('Riesgo ' + rie.toLowerCase(), { Bajo: 'ok', Medio: 'aviso', Alto: 'error', Crítico: 'error' }[rie])}${pastilla(ver)}${pastilla(us + ' personas')}</div>
    <dl class="dl"><dt>Ámbito</dt><dd>${amb}</dd><dt>Dueño del rol</dt><dd>${dueno}</dd><dt>Recertificación</dt><dd>${rie === 'Crítico' || rie === 'Alto' ? 'Trimestral' : 'Semestral'}</dd><dt>Asignación</dt><dd>${amb.includes('JIT') ? 'Solo elevación temporal con aprobación' : 'Por puesto o solicitud aprobada'}</dd></dl>
    ${PERMISOS.map(([g, ps]) => { const t = ps.filter(([c]) => perms.includes(c)); return t.length ? `<section><span class="etiqueta">${g}</span><div class="fila-btn">${t.map(([c, l]) => `<span class="pastilla info" title="${c}">${l}</span>`).join('')}</div></section>` : ''; }).join('')}
    <section><span class="etiqueta">Justificación documentada</span><p class="pequeno suave">${amb.includes('JIT') ? 'Rol crítico: nadie lo tiene de forma permanente. Se activa por un máximo de 4 horas, con número de cambio aprobado, y cada acción queda en la bitácora con la elevación que la permitió.' : 'Privilegios mínimos para cumplir las tareas del puesto, revisados por el dueño del rol en cada versión.'}</p></section>
    <div class="fila-btn"><button class="btn sec chico" type="button" data-toast="Nueva versión del rol en borrador; requiere aprobación del dueño y del oficial de seguridad"><i data-lucide="git-branch-plus"></i>Nueva versión</button><button class="btn sec chico" type="button" data-toast="Lista de personas con este rol exportada"><i data-lucide="download"></i>Exportar miembros</button></div>`);
}

/* Simulador de decisiones de acceso (PDP) */
const OBJETOS = {
  exp42: { n: 'EXP-LEG-2026-0042 · Contrato Cliente Norte', area: 'Legal', nivel: 'Interno', hold: false },
  leg05: { n: 'EXP-LEG-2025-0090 · Proceso judicial', area: 'Legal', nivel: 'Confidencial', hold: true },
  th02: { n: 'EXP-TH-2026-0117 · Expediente de personal', area: 'Talento Humano', nivel: 'Confidencial', hold: false },
  fin01: { n: 'FIN-FAC-88123 · Factura electrónica', area: 'Finanzas', nivel: 'Interno', hold: false }
};
const ROL_PERMS = { avargas: 0, cjimenez: 2, msolis: 3, murena: 4, smena: 6, jgarcia: 4 };
function evaluar(uid, accion, oid, ctx) {
  const u = USUARIOS.find(x => x.id === uid), o = OBJETOS[oid], t = [];
  const perms = CATALOGO[ROL_PERMS[uid]][8];
  const paso = (txt, res, cls = '') => t.push([txt, res, cls]);
  paso(`Identidad verificada: ${u.n} · sesión con ${ctx.mfa ? 'MFA reciente' : 'MFA de hace más de 8 h'}`, 'Continúa');
  if (u.e !== 'Activo') { paso('Estado de la cuenta: ' + u.e, 'DENEGAR', 'niega'); return [false, 'POL-00 · cuenta no activa', t]; }
  if (uid === 'smena' && accion.startsWith('doc.')) { paso('POL-06 · los administradores de plataforma no leen contenido (denegación prioritaria)', 'DENEGAR', 'niega'); return [false, 'POL-06 · segregación: administrar ≠ leer', t]; }
  const tiene = perms.includes(accion);
  paso(`RBAC · rol «${CATALOGO[ROL_PERMS[uid]][0]}» ${tiene ? 'incluye' : 'no incluye'} ${accion}`, tiene ? 'Continúa' : 'DENEGAR', tiene ? '' : 'niega');
  if (!tiene) return [false, 'RBAC · privilegio no asignado al rol', t];
  if (uid === 'smena' && accion.startsWith('doc.')) { paso('POL-06 · los administradores de plataforma no leen contenido', 'DENEGAR', 'niega'); return [false, 'POL-06 · segregación: administrar ≠ leer', t]; }
  const mismaArea = u.a === o.area || ['Auditoría Interna', 'Gestión Documental', 'Externo'].includes(u.a);
  paso(`ABAC · área de la persona (${u.a}) frente al área dueña (${o.area})`, mismaArea ? 'Continúa' : 'DENEGAR', mismaArea ? '' : 'niega');
  if (!mismaArea) return [false, 'POL-01 · solo su área, salvo autorización expresa', t];
  if (o.nivel === 'Confidencial') {
    const ok = ctx.disp && ctx.red && ctx.mfa && u.a !== 'Externo';
    paso(`POL-04 · Confidencial exige dispositivo administrado, red corporativa y MFA reciente`, ok ? 'Continúa' : 'DENEGAR', ok ? '' : 'niega');
    if (!ok) return [false, 'POL-04 · contexto insuficiente para Confidencial', t];
  }
  if (accion === 'doc.descargar' && !ctx.disp) { paso('POL-05 · descargas solo desde dispositivos administrados', 'DENEGAR', 'niega'); return [false, 'POL-05 · DLP', t]; }
  if (o.hold && accion === 'arc.eliminar_proponer') { paso('Legal hold vigente sobre el objeto', 'DENEGAR', 'niega'); return [false, 'Legal hold', t]; }
  paso('Excepciones del objeto: ninguna restrictiva', 'Continúa');
  paso(`Decisión: PERMITIR ${accion} · obligación: marca de agua${o.nivel === 'Confidencial' ? ' y registro reforzado' : ''}`, 'PERMITIR', 'decide');
  return [true, 'POL-01 + RBAC', t];
}

V.roles = {
  migas: 'Seguridad|Roles y privilegios', hu: 'P-08 · EP-11',
  html: `
  ${cab('Control de acceso · RBAC + ABAC + JIT', 'Roles y privilegios', 'Nadie tiene acceso a todo ni privilegios de administración permanentes. Los permisos combinan rol, atributos y contexto, se heredan con la restricción más limitante y se recertifican.', ['HU-ACC-003', 'HU-ACC-005…011', 'HU-VIS-004', 'HU-SAL-004'])}
  <div style="margin-bottom:16px">${pest('rol', [['cat', 'Catálogo de roles'], ['perm', 'Permisos'], ['mat', 'Matriz por objeto'], ['pol', 'Políticas'], ['jit', 'Acceso privilegiado', 2], ['rec', 'Recertificación'], ['sod', 'Segregación'], ['sim', 'Simulador']])}</div>
  <div data-panel="rol-cat" class="tarjeta">
    <div class="tarjeta-cab"><div><h2>Catálogo de roles · versión 12</h2><p>Haga clic en un rol para ver sus permisos y su justificación</p></div><button class="btn" type="button" data-toast="Nuevo rol en borrador: requiere dueño, justificación y aprobación"><i data-lucide="plus"></i>Nuevo rol</button></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Rol</th><th>Ámbito</th><th>Personas</th><th>Permisos</th><th>Riesgo</th><th>Versión</th><th>Dueño</th></tr></thead><tbody>
      ${CATALOGO.map(([n, d, amb, us, np, rie, ver, dueno], i) => `<tr class="fila-click" tabindex="0" data-rol="${i}"><td><div class="doc"><b>${n}</b><small>${d}</small></div></td><td class="pequeno">${amb}</td><td class="num">${amb.includes('JIT') ? '0 <small class="tenue">· elegibles 2</small>' : us}</td><td class="num">${np}</td><td>${pastilla(rie, { Bajo: 'ok', Medio: 'aviso', Alto: 'error', Crítico: 'error' }[rie])}</td><td class="mono">${ver}</td><td class="pequeno">${dueno}</td></tr>`).join('')}
    </tbody></table></div>
  </div>
  <div data-panel="rol-perm" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Catálogo de permisos</h2><p>${PERMISOS.reduce((a, [, p]) => a + p.length, 0)} permisos atómicos. Los roles solo agrupan permisos; el código se usa en la API y en la bitácora.</p></div></div>
    <div class="rejilla r-3">${PERMISOS.map(([g, ps]) => `<div class="tarjeta plana"><h3 style="margin-bottom:10px">${g}</h3><div class="lista">${ps.map(([c, l]) => `<div><div class="txt"><b>${l}</b><small class="mono">${c}</small></div></div>`).join('')}</div></div>`).join('')}</div>
  </div>
  <div data-panel="rol-mat" class="tarjeta" hidden>
    <div class="tarjeta-cab">
      <div class="campo" style="min-width:280px"><span><label for="objeto-acc">Objeto</label></span><select id="objeto-acc"><option>EXP-LEG-2026-0042 · Contrato Cliente Norte</option><option>Serie LEG-02 · Contratos con clientes</option></select></div>
      <div class="fila-btn pequeno tenue"><span class="fila-btn" style="gap:6px"><input type="checkbox" checked disabled style="accent-color:var(--icono)" aria-hidden="true">Heredado de la serie</span><span class="fila-btn" style="gap:6px"><input type="checkbox" checked disabled style="accent-color:var(--azul)" aria-hidden="true">Asignado en este objeto</span></div>
    </div>
    <div id="acc-mensaje"></div>
    <div class="tabla-envoltura"><table class="tabla matriz" id="matriz"></table></div>
  </div>
  <div data-panel="rol-pol" hidden>
    <div class="aviso-banda info" style="margin-bottom:16px"><i data-lucide="info"></i><div>Las políticas se evalúan igual en la interfaz, la API, la búsqueda, el visor y el asistente de IA. Una denegación siempre gana sobre un permiso.</div></div>
    <div class="rejilla r-2">${[
      ['POL-01', 'Acceso por área', 'ef-p', 'PERMITIR', `<span class="op">acción</span> ∈ rol.permisos <span class="op">Y</span> usuario.área = objeto.área_dueña <span class="op">Y</span> objeto.nivel ∈ {Público, Interno}`, 'v4 · prioridad 100'],
      ['POL-02', 'Autorización expresa entre áreas', 'ef-p', 'PERMITIR', `<span class="op">existe</span> autorización(usuario, objeto) <span class="op">Y</span> autorización.vence &gt; ahora <span class="op">Y</span> acción ∈ autorización.alcance`, 'v2 · prioridad 90'],
      ['POL-04', 'Contexto para Confidencial', 'ef-n', 'DENEGAR', `objeto.nivel = Confidencial <span class="op">Y</span> (dispositivo.administrado = falso <span class="op">O</span> red ≠ corporativa <span class="op">O</span> mfa.antigüedad &gt; 8 h)`, 'v3 · prioridad 10'],
      ['POL-05', 'Descargas solo en equipos de la Empresa', 'ef-n', 'DENEGAR', `acción = doc.descargar <span class="op">Y</span> dispositivo.administrado = falso`, 'v1 · prioridad 10'],
      ['POL-06', 'Administrar no es leer', 'ef-n', 'DENEGAR', `usuario.rol ∈ {Administrador de plataforma, de almacenamiento, de claves} <span class="op">Y</span> acción ∈ doc.*`, 'v1 · prioridad 1'],
      ['POL-07', 'Datos sensibles nominales', 'ef-n', 'DENEGAR', `objeto.etiquetas ∋ «datos sensibles» <span class="op">Y</span> usuario ∉ objeto.autorizados_nominales`, 'v2 · prioridad 5']
    ].map(([c, t, ef, e, x, v]) => `<div class="regla"><div class="espacio"><b>${c} · ${t}</b><span class="pequeno tenue">${v}</span></div><div class="expr"><span class="${ef}">${e}</span> SI ${x}</div><div class="fila-btn"><button class="btn fantasma chico" type="button" data-toast="Prueba de la política contra 1.000 decisiones de ayer: sin cambios inesperados" data-toast-tipo="ok"><i data-lucide="flask-conical"></i>Probar</button><button class="btn fantasma chico" type="button" data-toast="Historial de versiones de ${c}"><i data-lucide="history"></i>Versiones</button></div></div>`).join('')}</div>
  </div>
  <div data-panel="rol-jit" hidden>
    <div class="rejilla r-principal">
      <div class="pila">
        <div class="tarjeta"><div class="tarjeta-cab"><div><h2>Elevaciones activas</h2><p>Privilegios críticos con fecha de vencimiento</p></div></div>
          <div class="lista"><div><span class="ico-c aviso"><i data-lucide="shield-alert"></i></span><div class="txt"><b>Sofía Mena · Administrador de almacenamiento</b><small>Cambio CHG-2291 «Agregar bucket de réplica» · aprobó Diego Araya · sesión grabada</small></div><div style="text-align:right"><span class="cuenta-reg" data-cuenta-reg="6130">1:42:10</span><br><button class="btn sec chico" type="button" data-toast="Elevación revocada antes de tiempo" data-toast-tipo="ok" style="margin-top:4px">Revocar</button></div></div></div>
        </div>
        <div class="tarjeta"><div class="tarjeta-cab"><h2>Solicitudes pendientes</h2></div>
          <div class="lista"><div><span class="ico-c"><i data-lucide="key-round"></i></span><div class="txt"><b>Diego Araya · Administrador de claves · 1 hora</b><small>Rotación anticipada de kek-confidencial-v2 · requiere 2 aprobadores distintos del solicitante</small></div><div class="fila-btn" id="jit-aprob"><button class="btn chico" type="button" id="btn-jit-ok">Aprobar (1 de 2)</button></div></div></div>
        </div>
      </div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Reglas de elevación</h2></div><div class="lista">
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">Duración máxima: 4 horas; se cierra sola</span></div>
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">Justificación y número de cambio obligatorios</span></div>
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">Roles críticos: dos aprobadores, ninguno el solicitante</span></div>
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">MFA resistente a phishing al activar</span></div>
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">Solo desde estaciones de administración</span></div>
        <div><i data-lucide="check" style="color:var(--ok)"></i><span class="pequeno">Cada acción se marca en la bitácora con la elevación</span></div>
      </div><button class="btn" type="button" style="margin-top:14px" data-toast="Formulario de elevación (simulado)"><i data-lucide="arrow-up-circle"></i>Solicitar elevación</button></div>
    </div>
  </div>
  <div data-panel="rol-rec" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Recertificación del 4.º trimestre</h2><p>Cada jefatura confirma o revoca los accesos de su equipo · cierra el 15/12/2026</p></div>${pastilla('68 %', 'aviso')}</div>
    <div class="barra" style="margin-bottom:14px"><span style="width:68%"></span></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Persona</th><th>Acceso</th><th>Último uso</th><th>Sugerencia</th><th>Decisión</th></tr></thead><tbody>
      ${[['Ana Lucía Vargas', 'Finanzas · visualizar (temporal)', 'Hace 2 días', 'Mantener hasta su vencimiento'], ['Laura Pérez', 'Legal · ver metadatos', 'Hace 94 días', 'Revocar: sin uso en 90 días'], ['Roberto Castro', 'Compras · firmar por lote', 'Nunca', 'Revocar: nunca usado'], ['Carlos Jiménez', 'Firmante delegado (Gerencia)', 'Hace 6 días', 'Mantener']].map(([p, a, u, s]) => `<tr><td><b>${p}</b></td><td class="pequeno">${a}</td><td class="pequeno">${u}</td><td class="pequeno">${s.startsWith('Revocar') ? `<span style="color:var(--error)">${s}</span>` : s}</td><td><div class="fila-btn" data-rec><button class="btn chico" type="button" data-d="Confirmado">Confirmar</button><button class="btn peligro chico" type="button" data-d="Revocado">Revocar</button></div></td></tr>`).join('')}
    </tbody></table></div>
  </div>
  <div data-panel="rol-sod" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Reglas de segregación de funciones</h2><p>Combinaciones que el sistema impide al asignar roles o al ejecutar acciones</p></div></div>
    <div class="aviso-banda error pequeno" style="margin-bottom:12px"><i data-lucide="split"></i><div><b>1 conflicto detectado:</b> Juan García (invitado) tiene «Auditor» y se solicitó «Colaborador productor» en Compras. La solicitud quedó bloqueada.</div></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Regla</th><th>Combinación incompatible</th><th>Tipo</th><th>Intentos (30 días)</th></tr></thead><tbody>
      ${[['SOD-01', 'Proponer y aprobar la misma eliminación', 'Por acción', 1], ['SOD-02', 'Administrar permisos y auditar', 'Por rol', 0], ['SOD-03', 'Administrar la plataforma y consultar la bitácora', 'Por rol', 0], ['SOD-04', 'Administrar almacenamiento y gestionar claves', 'Por rol', 0], ['SOD-05', 'Solicitar y aprobar la propia elevación', 'Por acción', 2], ['SOD-06', 'Crear un proveedor de pago y aprobar su factura', 'Por acción', 0]].map(([c, d, t, n]) => `<tr><td class="mono">${c}</td><td>${d}</td><td class="pequeno">${t}</td><td class="num">${n ? pastilla(n + ' bloqueado' + (n > 1 ? 's' : ''), 'error') : '0'}</td></tr>`).join('')}
    </tbody></table></div>
  </div>
  <div data-panel="rol-sim" hidden>
    <div class="rejilla r-lateral-der" style="grid-template-columns:minmax(0,.9fr) minmax(0,1.1fr)">
      <div class="tarjeta">
        <div class="tarjeta-cab"><div><h2>¿Puede esta persona hacer esto?</h2><p>Evalúa las mismas reglas que usa el sistema en producción</p></div></div>
        <div style="display:grid;gap:12px">
          <label class="campo"><span>Persona</span><select id="sim-u">${USUARIOS.filter(u => ROL_PERMS[u.id] != null).map(u => `<option value="${u.id}">${u.n} · ${u.p}</option>`).join('')}</select></label>
          <label class="campo"><span>Acción</span><select id="sim-a">${PERMISOS.slice(0, 4).flatMap(([, ps]) => ps).map(([c, l]) => `<option value="${c}" ${c === 'doc.descargar' ? 'selected' : ''}>${l} · ${c}</option>`).join('')}</select></label>
          <label class="campo"><span>Objeto</span><select id="sim-o">${Object.entries(OBJETOS).map(([k, o]) => `<option value="${k}">${o.n} · ${o.nivel}</option>`).join('')}</select></label>
          <span class="etiqueta">Contexto</span>
          <label class="interruptor">Dispositivo administrado<input type="checkbox" id="sim-disp" checked></label>
          <label class="interruptor">Red corporativa<input type="checkbox" id="sim-red" checked></label>
          <label class="interruptor">MFA en las últimas 8 horas<input type="checkbox" id="sim-mfa" checked></label>
          <button class="btn" type="button" id="btn-sim"><i data-lucide="flask-conical"></i>Evaluar</button>
        </div>
      </div>
      <div class="tarjeta" id="sim-res"><p class="tenue">Elija una persona, una acción y un objeto, y pulse «Evaluar».</p></div>
    </div>
  </div>`,
  init() {
    $$('[data-rol]').forEach(f => { f.addEventListener('click', () => cajonRol(+f.dataset.rol)); f.addEventListener('keydown', e => { if (e.key === 'Enter') cajonRol(+f.dataset.rol); }); });
    const PRIV = ['Ver metadatos', 'Visualizar', 'Descargar', 'Imprimir', 'Anotar', 'Editar', 'Incorporar', 'Firmar', 'Contrafirmar', 'Reclasificar', 'Desglosar', 'Transferir', 'Eliminar', 'Adm. permisos'];
    const PRINC = [
      { n: 'Área Legal', d: 'Rol colaborador · heredado', h: [1,1,0,0,1,0,1,1,0,0,0,0,0,0], p: [] },
      { n: 'Carlos Jiménez Mora', d: 'Jefatura · heredado + asignado', h: [1,1,1,1,1,0,1,1,0,0,1,0,0,0], p: [5, 13] },
      { n: 'Gestión Documental', d: 'Gestor · heredado', h: [1,0,0,0,0,0,0,0,0,1,0,1,0,0], p: [] },
      { n: 'Auditoría Interna', d: 'Temporal hasta 15/12 · solo lectura', h: [0,0,0,0,0,0,0,0,0,0,0,0,0,0], p: [0, 1], aud: true },
      { n: 'Área Finanzas', d: 'Excepción restrictiva: excluida', h: [0,0,0,0,0,0,0,0,0,0,0,0,0,0], p: [], excl: true }
    ];
    $('#matriz').innerHTML = `<thead><tr><th>Persona o grupo</th>${PRIV.map(p => `<th class="rot">${p}</th>`).join('')}</tr></thead><tbody>${PRINC.map((r, i) => `<tr><td class="prin"><div class="doc"><b>${r.n}</b><small>${r.d}</small></div></td>${PRIV.map((p, j) => `<td class="c"><input type="checkbox" aria-label="${p} para ${r.n}" data-i="${i}" data-j="${j}" ${r.h[j] || r.p.includes(j) ? 'checked' : ''} class="${r.h[j] ? 'heredado' : ''}" ${r.excl ? 'disabled' : ''}></td>`).join('')}</tr>`).join('')}</tbody>`;
    $('#matriz').addEventListener('change', e => {
      const c = e.target, r = PRINC[c.dataset.i], j = +c.dataset.j, m = $('#acc-mensaje');
      if (r.aud && j > 1 && c.checked) { c.checked = false; m.innerHTML = `<div class="aviso-banda error pequeno" style="margin-bottom:12px"><i data-lucide="split"></i><div><b>No permitido.</b> Auditoría solo puede tener lectura (SOD-02). El intento quedó registrado.</div></div>`; iconos(); return; }
      if (c.classList.contains('heredado') && !c.checked) { m.innerHTML = `<div class="aviso-banda info pequeno" style="margin-bottom:12px"><i data-lucide="info"></i><div>Retiró un permiso heredado: se crea una <b>excepción restrictiva</b> con autor, motivo y vigencia.</div></div>`; iconos(); return; }
      m.innerHTML = ''; tostada(`${c.checked ? 'Otorgado' : 'Retirado'}: ${PRIV[j]} a ${r.n}. Cambio auditado.`, 'ok');
    });
    let aprob = 0;
    $('#btn-jit-ok').addEventListener('click', () => {
      if (rol === 'seguridad') { tostada('Bloqueado (SOD-05): no puede aprobar una elevación que usted solicitó.', 'error'); return; }
      aprob++; if (aprob === 1) { $('#btn-jit-ok').textContent = 'Aprobar (2 de 2)'; tostada('Primera aprobación registrada. Falta una persona distinta.', 'ok'); }
      else { $('#jit-aprob').innerHTML = pastilla('Aprobada · activa al usarla', 'ok'); tostada('Elevación aprobada por dos personas. Vence 1 hora después de activarse.', 'ok'); iconos(); }
    });
    $$('[data-rec] button').forEach(b => b.addEventListener('click', () => { b.parentElement.innerHTML = pastilla(b.dataset.d, b.dataset.d === 'Revocado' ? 'error' : 'ok'); tostada(`${b.dataset.d}. Decisión registrada con su nombre y fecha.`, 'ok'); }));
    $('#btn-sim').addEventListener('click', () => {
      const [ok, motivo, traza] = evaluar($('#sim-u').value, $('#sim-a').value, $('#sim-o').value, { disp: $('#sim-disp').checked, red: $('#sim-red').checked, mfa: $('#sim-mfa').checked });
      $('#sim-res').innerHTML = `<div class="veredicto ${ok ? 'ok' : 'no'}"><span class="ico-c ${ok ? 'ok' : 'error'}"><i data-lucide="${ok ? 'circle-check' : 'ban'}"></i></span><div><b>${ok ? 'Permitido' : 'Denegado'}</b><div class="pequeno suave">Regla determinante: ${motivo}</div></div></div>
        <h3 style="margin:16px 0 8px">Cómo se decidió</h3><ol class="traza">${traza.map(([x, r, c]) => `<li class="${c}"><span>${x}</span><b class="pequeno">${r}</b></li>`).join('')}</ol>
        <p class="pequeno tenue" style="margin-top:12px">La simulación no da acceso ni queda como acceso en la bitácora; se registra como «consulta de simulador».</p>`;
      iconos();
    });
  }
};

/* ─────────── BITÁCORA ─────────── */
const CATS = ['Autenticación', 'Acceso a contenido', 'Cambios de contenido', 'Firma', 'Permisos e identidad', 'Archivo y retención', 'Almacenamiento y claves', 'Administración', 'IA', 'Sistema'];
const EVENTOS = [
  ['10:42:07.118', 'info', 'Acceso a contenido', 'avargas', 'A. Vargas · Colaboradora', 'DOC.VIEW', 'Visualizar', 'LEG-CAR-0412-2026', 'Permitido', '10.5.12.44', 'POL-01 · RBAC colaborador'],
  ['10:41:55.902', 'media', 'Acceso a contenido', 'avargas', 'A. Vargas · Colaboradora', 'DOC.DOWNLOAD', 'Descargar (API)', 'LEG-CAR-0412-2026', 'Denegado 403', '10.5.12.44', 'RBAC · doc.descargar no asignado en el objeto'],
  ['10:38:12.411', 'info', 'Firma', 'svc-firma', 'Sello de la Empresa · servicio', 'SIG.INDEX', 'Firmar índice', 'EXP-LEG-2026-0042', 'Éxito', 'svc-firma', 'Hito de remisión'],
  ['10:31:44.090', 'critica', 'Acceso a contenido', 'lperez', 'L. Pérez · Colaboradora', 'DLP.BLOCK', 'Descarga masiva bloqueada', '64 documentos · FIN-01', 'Bloqueado', '10.5.30.8', 'REG-01 · más de 50 descargas en 10 min'],
  ['10:21:40.007', 'alta', 'Archivo y retención', 'msolis', 'M. F. Solís · Gestora', 'RET.APPROVE', 'Aprobar eliminación', 'ELM-2026-006', 'Bloqueado', '10.5.3.18', 'SOD-01 · proponente = aprobador'],
  ['10:05:12.551', 'alta', 'Permisos e identidad', 'smena', 'S. Mena · Admin. plataforma', 'PIM.ACTIVATE', 'Activar elevación', 'Administrador de almacenamiento', 'Éxito', '10.5.1.20', 'CHG-2291 · aprobó D. Araya'],
  ['10:09:30.204', 'media', 'Almacenamiento y claves', 'smena', 'S. Mena · Admin. almacenamiento', 'STO.PROVIDER.UPDATE', 'Modificar proveedor', 'S3 · sgdi-replica', 'Éxito', '10.5.1.20', 'Durante elevación CHG-2291'],
  ['09:58:03.660', 'info', 'IA', 'avargas', 'Asistente IA · A. Vargas', 'AI.ASK', 'Consulta al asistente', '3 documentos citados', 'Respondida', 'svc-rag', 'Solo documentos con privilegio'],
  ['09:12:47.330', 'info', 'Cambios de contenido', 'cjimenez', 'C. Jiménez · Jefatura', 'DOC.RECLASSIFY', 'Reclasificar', 'LEG-MEM-0233-2026', 'Éxito', '10.5.12.10', 'Motivo: serie equivocada'],
  ['08:14:52.301', 'info', 'Cambios de contenido', 'svc-correo', 'Recepción · servicio', 'DOC.CAPTURE', 'Capturar y emitir acuse', 'REC-2026-03318', 'Éxito', 'svc-correo', 'Canal: Outlook'],
  ['07:02:11.884', 'alta', 'Autenticación', 'rcastro', 'R. Castro · Colaborador', 'AUTH.FAIL', 'Inicio de sesión', 'Entra ID · MFA', 'Fallido (5.º) · bloqueo', '186.15.x.x', 'País no permitido'],
  ['06:00:00.000', 'info', 'Sistema', 'svc-bitacora', 'Bitácora · servicio', 'LOG.SEAL', 'Sellar bloque', 'Bloque 48.212', 'Éxito', 'svc-bitacora', 'Raíz Merkle firmada + TSA'],
  ['02:00:14.712', 'info', 'Almacenamiento y claves', 'svc-claves', 'KMS · servicio', 'KEY.ROTATE', 'Rotar clave maestra', 'kek-interno-v3', 'Éxito', 'svc-claves', 'Rotación programada · re-envoltura de 41.220 DEK'],
  ['01:30:02.118', 'info', 'Administración', 'svc-config', 'Configuración · servicio', 'CFG.PROMOTE', 'Promover configuración', 'Flujo «Contratos» v7', 'Éxito', 'svc-config', 'Aprobado en pruebas por J. Mora']
];
function cajonEvento(i) {
  const [h, sev, cat, uid, actor, cod, acc, obj, res, ip, mot] = EVENTOS[i];
  const neg = /Denegado|Bloqueado|Fallido/.test(res);
  const diff = cod === 'DOC.RECLASSIFY' ? ['serie: LEG-03 Asesorías', 'serie: LEG-02 Contratos con clientes'] : cod === 'STO.PROVIDER.UPDATE' ? ['replicacion.destino: null\nobject_lock: GOVERNANCE', 'replicacion.destino: sgdi-replica-us-east-1\nobject_lock: COMPLIANCE (10 años)'] : null;
  abrirCajon(acc, `${cod} · ${h} · hoy`, `
    <div class="fila-btn"><span class="pastilla ${neg ? 'error' : 'ok'}">${res}</span>${pastilla(cat)}<span class="pastilla"><span class="sev ${sev}"></span>Severidad ${sev}</span></div>
    <section><span class="etiqueta">Evento</span><dl class="dl"><dt>Identificador</dt><dd class="mono">evt_01JD${(48212 * 7 + i).toString(36).toUpperCase()}Q8K2</dd><dt>Correlación</dt><dd class="mono">trx_7f2a91c0 · 4 eventos</dd><dt>Hora</dt><dd class="mono">2026-11-28T${h}-06:00 · NTP ±2 ms</dd><dt>Código</dt><dd class="mono">${cod}</dd></dl></section>
    <section><span class="etiqueta">Quién</span><dl class="dl"><dt>Actor</dt><dd>${actor}</dd><dt>Tipo</dt><dd>${uid.startsWith('svc') ? 'Identidad administrada de servicio' : 'Persona'}</dd><dt>Sesión</dt><dd class="mono">ses_${uid}_0811</dd><dt>Autenticación</dt><dd>${uid.startsWith('svc') ? 'Certificado de servicio' : 'Passkey · hace 2 h 41 min'}</dd><dt>Dispositivo</dt><dd>${uid === 'rcastro' ? 'Desconocido · no administrado' : uid.startsWith('svc') ? 'Servidor app-sgdi-02' : 'Administrado · cumple políticas'}</dd><dt>Origen</dt><dd class="mono">${ip}${uid === 'rcastro' ? ' · Panamá (aprox.)' : ip.startsWith('10.') ? ' · red corporativa' : ''}</dd><dt>Agente</dt><dd class="pequeno">${uid.startsWith('svc') ? 'Sgdi.Worker/1.4' : 'Edge 142 · Windows 11'}</dd></dl></section>
    <section><span class="etiqueta">Sobre qué</span><dl class="dl"><dt>Objeto</dt><dd>${obj}</dd>${cod.startsWith('DOC') ? '<dt>Versión</dt><dd>v3 · PDF/A-2b</dd><dt>Confidencialidad</dt><dd>Interno</dd><dt>Ubicación</dt><dd>SharePoint · SGDI-Legal · ruta opaca</dd>' : ''}</dl></section>
    <section><span class="etiqueta">Decisión</span><div class="aviso-banda ${neg ? 'error' : 'ok'} pequeno"><i data-lucide="${neg ? 'ban' : 'circle-check'}"></i><div>${mot}</div></div></section>
    ${diff ? `<section><span class="etiqueta">Cambios</span><div class="diff"><div class="antes"><b>Antes</b>${diff[0].replace(/\n/g, '<br>')}</div><div class="despues"><b>Después</b>${diff[1].replace(/\n/g, '<br>')}</div></div></section>` : ''}
    <section><span class="etiqueta">Integridad</span><dl class="dl"><dt>Hash anterior</dt><dd class="mono" style="font-size:.7rem">4c17a9…0e3d22</dd><dt>Hash del evento</dt><dd class="mono" style="font-size:.7rem">b2e9f1…71aa09</dd><dt>Bloque</dt><dd>48.213 (se sella a las 11:00)</dd><dt>Copias</dt><dd>S3 Object Lock + NAS WORM · SIEM</dd></dl></section>
    <div class="fila-btn">
      <button class="btn sec chico" type="button" data-cerrar-cajon data-filtro-sesion="${uid}"><i data-lucide="list-filter"></i>Todo lo de esta sesión</button>
      <button class="btn sec chico" type="button" data-toast="Línea de tiempo de ${obj}: 31 eventos desde su captura"><i data-lucide="history"></i>Historia del objeto</button>
      <button class="btn sec chico" type="button" data-toast="Evento exportado en JSON firmado con el sello de la Empresa" data-toast-tipo="ok"><i data-lucide="file-signature"></i>Exportar firmado</button>
      ${neg ? '<button class="btn chico" type="button" data-toast="Caso INC-2026-0418 creado y asignado al oficial de seguridad" data-toast-tipo="ok"><i data-lucide="siren"></i>Crear caso</button>' : ''}
    </div>`);
}

V.bitacora = {
  migas: 'Seguridad|Bitácora', hu: 'EP-12 · RNF-AUD-001',
  html: `
  ${cab('Auditoría y trazabilidad · ISO/IEC 27001 A.8.15-A.8.17', 'Bitácora', 'Registra quién hizo qué, sobre qué, cuándo, desde dónde, con qué resultado y por qué regla. Solo admite inserciones, se encadena por hash, se sella cada hora y se replica en almacenamiento inmutable.', ['HU-AUD-001…005', 'HU-INN-008', 'HU-ACC-011'], `<button class="btn sec" type="button" id="btn-cadena"><i data-lucide="link"></i>Verificar cadena</button><button class="btn" type="button" id="btn-exportar-bit"><i data-lucide="file-signature"></i>Exportar extracto firmado</button>`)}
  <div id="cadena-resultado"></div>
  <div class="rejilla r-4" style="margin-bottom:16px">
    <div class="tarjeta kpi"><span class="etq"><i data-lucide="activity"></i>Eventos hoy</span><span class="val">48.212</span><small>Pico: 3.410 a las 09:00</small></div>
    <div class="tarjeta kpi aviso"><span class="etq"><i data-lucide="ban"></i>Denegados hoy</span><span class="val">312</span><small>0,6 % · 41 personas</small></div>
    <div class="tarjeta kpi urgente"><span class="etq"><i data-lucide="siren"></i>Alertas abiertas</span><span class="val">3</span><small>1 crítica</small></div>
    <div class="tarjeta kpi ok"><span class="etq"><i data-lucide="shield-check"></i>Integridad</span><span class="val">Íntegra</span><small>Último sello: hoy 10:00</small></div>
  </div>
  <div style="margin-bottom:16px">${pest('bit', [['ev', 'Eventos'], ['al', 'Alertas y reglas', 3], ['int', 'Integridad'], ['ret', 'Retención y envío'], ['meta', 'Quién consultó la bitácora']])}</div>
  <div data-panel="bit-ev" class="tarjeta">
    <div style="display:grid;gap:12px;margin-bottom:14px">
      <form class="consulta" id="form-consulta"><i data-lucide="terminal" style="width:16px;color:var(--icono)"></i><label for="consulta-bit" class="sr">Consulta</label><input id="consulta-bit" placeholder='actor:avargas resultado:denegado objeto:LEG-*' spellcheck="false"><button class="btn chico" type="submit">Consultar</button></form>
      <div class="espacio">
        <div class="chips" id="chips-cat"><button class="chip" type="button" aria-pressed="true" data-c="">Todas <span class="n">${EVENTOS.length}</span></button>${CATS.map(c => { const n = EVENTOS.filter(e => e[2] === c).length; return n ? `<button class="chip" type="button" aria-pressed="false" data-c="${c}">${c} <span class="n">${n}</span></button>` : ''; }).join('')}</div>
        <div class="seg" data-libre style="min-width:240px"><button type="button" aria-pressed="false">1 h</button><button type="button" aria-pressed="true">24 h</button><button type="button" aria-pressed="false">7 d</button><button type="button" aria-pressed="false">Rango…</button></div>
      </div>
      <label class="interruptor" style="justify-content:flex-start;gap:10px;width:max-content"><input type="checkbox" id="solo-neg">Solo denegados y bloqueados</label>
    </div>
    <div style="margin-bottom:14px"><div class="histograma" aria-label="Eventos por hora en las últimas 24 horas">${[12, 8, 40, 6, 5, 4, 30, 62, 88, 100, 74, 58, 0, 0, 0, 0, 0, 0, 0, 0, 0, 22, 18, 14].map((v, i) => `<span style="height:${Math.max(2, v)}%" class="${[9, 10].includes(i) ? 'den' : ''}" title="${i}:00 · ${Math.round(v * 34.1)} eventos"></span>`).join('')}</div><div class="histo-eje"><span>00:00</span><span>06:00</span><span>12:00</span><span>18:00</span><span>23:00</span></div></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Hora</th><th>Categoría</th><th>Actor</th><th>Acción</th><th>Objeto</th><th>Resultado</th><th>Origen</th></tr></thead><tbody id="tabla-ev"></tbody></table></div>
    <p class="pequeno tenue" style="margin-top:10px">Haga clic en un evento para ver todo su detalle: identidad, dispositivo, objeto, regla que decidió, cambios e integridad.</p>
  </div>
  <div data-panel="bit-al" hidden>
    <div class="rejilla r-principal">
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Alertas abiertas</h2></div><div class="lista">
        <div><span class="ico-c error"><i data-lucide="download"></i></span><div class="txt"><b>Descarga masiva · Laura Pérez · 64 documentos en 8 min</b><small>ALR-0912 · crítica · DLP bloqueó la sesión automáticamente · enviada a Microsoft Sentinel</small></div><button class="btn chico" type="button" data-toast="Alerta asignada a usted" data-toast-tipo="ok">Atender</button></div>
        <div><span class="ico-c aviso"><i data-lucide="globe"></i></span><div class="txt"><b>Inicios fallidos desde país no permitido · Roberto Castro</b><small>ALR-0911 · alta · cuenta bloqueada · posible robo de credenciales</small></div><button class="btn sec chico" type="button" data-toast="Alerta asignada a usted" data-toast-tipo="ok">Atender</button></div>
        <div><span class="ico-c aviso"><i data-lucide="shield-alert"></i></span><div class="txt"><b>Cambio de proveedor de almacenamiento en horario laboral</b><small>ALR-0910 · media · con elevación CHG-2291 válida · confirmar y cerrar</small></div><button class="btn sec chico" type="button" data-toast="Alerta cerrada como esperada; queda la justificación" data-toast-tipo="ok">Cerrar</button></div>
      </div></div>
      <div class="tarjeta"><div class="tarjeta-cab"><h2>Destinos</h2></div><div class="lista">
        <div><span class="ico-c ok"><i data-lucide="radar"></i></span><div class="txt"><b>Microsoft Sentinel</b><small>Conectado · retraso medio 4 s</small></div></div>
        <div><span class="ico-c ok"><i data-lucide="server"></i></span><div class="txt"><b>Syslog CEF · siem.empresa.local</b><small>TLS · conectado</small></div></div>
        <div><span class="ico-c ok"><i data-lucide="mail"></i></span><div class="txt"><b>Correo al oficial de seguridad</b><small>Solo severidad alta y crítica</small></div></div>
      </div></div>
    </div>
    <div class="tarjeta" style="margin-top:16px"><div class="tarjeta-cab"><h2>Reglas de detección</h2><button class="btn sec chico" type="button" data-toast="Nueva regla en borrador">Nueva regla</button></div>
      <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Regla</th><th>Condición</th><th>Respuesta automática</th><th>Severidad</th><th>Activa</th></tr></thead><tbody>
        ${[['REG-01', 'Más de 50 descargas en 10 minutos por persona', 'Bloquear sesión + alerta', 'critica'], ['REG-02', '5 denegaciones seguidas sobre objetos de otra área', 'Alerta', 'alta'], ['REG-03', 'Acceso a Confidencial fuera de horario (20:00-06:00)', 'Exigir MFA + alerta', 'media'], ['REG-04', 'Uso de una cuenta de emergencia', 'Alerta inmediata a Gerencia y Seguridad', 'critica'], ['REG-05', 'Cambio masivo de permisos (más de 20 en 5 min)', 'Alerta', 'alta'], ['REG-06', 'Exportación o consulta amplia de la bitácora', 'Alerta', 'media'], ['REG-07', 'Fallo de verificación de integridad o de cifrado', 'Alerta crítica + detener escrituras', 'critica'], ['REG-08', 'Inicio de sesión desde un país no permitido', 'Bloquear + alerta', 'alta']].map(([c, d, r, s]) => `<tr><td class="mono">${c}</td><td>${d}</td><td class="pequeno">${r}</td><td><span class="sev ${s}"></span>${s}</td><td><label class="interruptor"><span class="sr">Activar ${c}</span><input type="checkbox" checked></label></td></tr>`).join('')}
      </tbody></table></div></div>
  </div>
  <div data-panel="bit-int" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Cadena de bloques sellados</h2><p>Cada evento incluye el hash del anterior. Cada hora se cierra un bloque con su raíz Merkle, firmada con el sello de la Empresa y con sello de tiempo de una TSA.</p></div></div>
    <div class="bloques">${[48208, 48209, 48210, 48211, 48212].map((b, i) => `<div class="bloque"><b>Bloque ${b.toLocaleString('es-CR')}</b><span class="pequeno tenue">${String(6 + i).padStart(2, '0')}:00 · ${[1240, 2210, 3020, 3410, 2988][i].toLocaleString('es-CR')} eventos</span><span class="hash">raíz ${['9a1f', '33c0', 'e71b', '0d4e', 'b2e9'][i]}…${['07be', '91a2', '44c0', 'd1f3', '71aa'][i]}</span>${pastilla('Firmado + TSA', 'ok')}</div>`).join('')}</div>
    <div class="rejilla r-3" style="margin-top:14px">
      <div class="tarjeta plana"><h3>Inmutable</h3><p class="pequeno suave" style="margin-top:6px">Copia en S3 con Object Lock en modo cumplimiento y en el NAS con instantáneas WORM. Nadie, ni la administración, puede borrar.</p></div>
      <div class="tarjeta plana"><h3>Verificable</h3><p class="pequeno suave" style="margin-top:6px">Cualquier auditor puede recalcular la cadena con la herramienta de verificación y la clave pública del sello.</p></div>
      <div class="tarjeta plana"><h3>Anclado</h3><p class="pequeno suave" style="margin-top:6px">La raíz diaria se publica en un servicio externo de sellado como evidencia independiente de no alteración.</p></div>
    </div>
  </div>
  <div data-panel="bit-ret" class="tarjeta" hidden>
    <div class="tarjeta-cab"><h2>Retención de la bitácora</h2></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Tipo de evento</th><th>Plazo</th><th>Almacenamiento</th></tr></thead><tbody>
      <tr><td>Autenticación y sesiones</td><td>5 años</td><td>Caliente 90 días → S3 Glacier</td></tr>
      <tr><td>Acceso a contenido</td><td>Vida del documento + 5 años</td><td>Caliente 1 año → frío</td></tr>
      <tr><td>Firma, contrafirma y resello</td><td>Permanente, junto al documento</td><td>S3 Object Lock</td></tr>
      <tr><td>Eliminaciones</td><td>Permanente, con el acta</td><td>S3 Object Lock + NAS WORM</td></tr>
      <tr><td>Permisos, roles y elevaciones</td><td>10 años</td><td>S3 Object Lock</td></tr>
      <tr><td>Administración, almacenamiento y claves</td><td>10 años</td><td>S3 Object Lock</td></tr>
    </tbody></table></div>
    <p class="pequeno tenue" style="margin-top:10px">Nunca menos que la vida del documento asociado. La telemetría técnica no guarda contenido de documentos.</p>
    <h3 style="margin:16px 0 8px">Formatos de exportación</h3>
    <div class="fila-btn">${pastilla('JSON firmado (JWS)', 'info')}${pastilla('CSV')}${pastilla('CEF / syslog')}${pastilla('OCSF')}</div>
  </div>
  <div data-panel="bit-meta" class="tarjeta" hidden>
    <div class="tarjeta-cab"><div><h2>Auditar a quien audita</h2><p>Toda consulta y exportación de la bitácora queda registrada en la propia bitácora</p></div></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Hora</th><th>Persona</th><th>Consulta</th><th>Resultados</th><th>Exportó</th></tr></thead><tbody>
      <tr><td class="mono">10:44</td><td>Diego Araya</td><td class="mono pequeno">actor:lperez desde:-1d</td><td class="num">412</td><td>No</td></tr>
      <tr><td class="mono">09:20</td><td>Lic. Marco Ureña</td><td class="mono pequeno">objeto:EXP-LEG-2026-0042</td><td class="num">31</td><td>${pastilla('JSON firmado', 'info')}</td></tr>
      <tr><td class="mono">Ayer 16:02</td><td>Juan García (invitado)</td><td class="mono pequeno">categoria:Firma desde:2026-01-01</td><td class="num">18.204</td><td>${pastilla('Bloqueado: más de 10.000 filas', 'aviso')}</td></tr>
    </tbody></table></div>
  </div>`,
  init() {
    let cat = '', q = '', soloNeg = false;
    const pintar = () => {
      const terms = q.toLowerCase().split(/\s+/).filter(Boolean);
      const filas = EVENTOS.map((e, i) => [e, i]).filter(([e]) => (!cat || e[2] === cat) && (!soloNeg || /Denegado|Bloqueado|Fallido/.test(e[8])) && terms.every(t => { const [k, v] = t.includes(':') ? t.split(':') : ['', t]; const val = (v || '').replace('*', ''); const campo = { actor: e[3] + e[4], resultado: e[8], objeto: e[7], accion: e[5] + e[6], categoria: e[2] }[k] ?? e.join(' '); return campo.toLowerCase().includes(val); }));
      $('#tabla-ev').innerHTML = filas.map(([e, i]) => `<tr class="fila-click" tabindex="0" data-ev="${i}"><td class="mono num">${e[0]}</td><td class="pequeno"><span class="sev ${e[1]}"></span>${e[2]}</td><td class="pequeno">${e[4]}</td><td><div class="doc"><b>${e[6]}</b><small class="mono">${e[5]}</small></div></td><td class="mono pequeno">${e[7]}</td><td><span class="pastilla ${/Denegado|Bloqueado|Fallido/.test(e[8]) ? 'error' : 'ok'}">${e[8]}</span></td><td class="mono pequeno">${e[9]}</td></tr>`).join('') || '<tr><td colspan="7" class="tenue">Ningún evento coincide con la consulta.</td></tr>';
    };
    $$('#chips-cat .chip').forEach(c => c.addEventListener('click', () => { cat = c.dataset.c; $$('#chips-cat .chip').forEach(x => x.setAttribute('aria-pressed', x === c)); pintar(); }));
    $('#form-consulta').addEventListener('submit', e => { e.preventDefault(); q = $('#consulta-bit').value; pintar(); tostada('Consulta registrada en la bitácora (auditar a quien audita).'); });
    $('#solo-neg').addEventListener('change', e => { soloNeg = e.target.checked; pintar(); });
    $('#tabla-ev').addEventListener('click', e => { const f = e.target.closest('[data-ev]'); if (f) cajonEvento(+f.dataset.ev); });
    $('#tabla-ev').addEventListener('keydown', e => { const f = e.target.closest('[data-ev]'); if (f && e.key === 'Enter') cajonEvento(+f.dataset.ev); });
    window.__filtrarSesion = (uid) => { $('#consulta-bit').value = 'actor:' + uid; q = $('#consulta-bit').value; pintar(); };
    if (!window.__filtroSesionListo) { window.__filtroSesionListo = true; document.addEventListener('click', e => { const b = e.target.closest('[data-filtro-sesion]'); if (b && $('#consulta-bit')) window.__filtrarSesion(b.dataset.filtroSesion); }); }
    $('#btn-cadena').addEventListener('click', async e => {
      const b = e.currentTarget; b.disabled = true; b.innerHTML = '<span class="giro"></span>Verificando…'; await esperar(1400);
      b.disabled = false; b.innerHTML = '<i data-lucide="link"></i>Verificar cadena';
      $('#cadena-resultado').innerHTML = `<div class="aviso-banda ok" style="margin-bottom:16px"><i data-lucide="shield-check"></i><div><b>Cadena íntegra.</b> 12.408.551 eventos y 7.932 bloques verificados desde el 01/01/2026. Firmas y sellos de tiempo válidos. Coincide con las copias de S3 y del NAS.</div></div>`; iconos();
    });
    $('#btn-exportar-bit').addEventListener('click', () => dialogo({ titulo: 'Exportar extracto firmado', sub: 'La exportación también queda en la bitácora',
      cuerpo: `<label class="campo"><span>Consulta</span><input class="mono" value="${($('#consulta-bit').value || 'objeto:EXP-LEG-2026-0042').replace(/"/g, '&quot;')}"></label><div class="rejilla-campos"><label class="campo"><span>Formato</span><select><option>JSON firmado (JWS)</option><option>CSV + firma separada</option><option>CEF</option></select></label><label class="campo"><span>Motivo <em>*</em></span><input value="Auditoría AI-EST-07-2026"></label></div><div class="aviso-banda info pequeno"><i data-lucide="info"></i><div>Límite: 10.000 eventos por exportación. Incluye la prueba de integridad del rango.</div></div>`,
      pie: '<button class="btn sec" type="button" data-cerrar>Cancelar</button><button class="btn" type="button" data-cerrar data-toast="Extracto de 31 eventos exportado y firmado" data-toast-tipo="ok">Exportar</button>' }));
    pintar();
  }
};

/* ─────────── GOBERNANZA DE IA ─────────── */
V.ia = {
  migas: 'Seguridad|Gobernanza de IA', hu: 'EP-19 · RNF-IA',
  html: `
  ${cab('IA responsable · ISO/IEC 42001 · NIST AI RMF', 'Gobernanza de IA', 'La IA asiste y la persona decide. Ninguna capacidad puede eliminar, disponer, cambiar privilegios ni bajar un nivel de confidencialidad.', ['HU-IA-001…012', 'RNF-IA-001', 'RNF-IA-002'])}
  <div class="aviso-banda ia" style="margin-bottom:16px"><i data-lucide="shield"></i><div>Los datos se procesan solo en la instancia de IA autorizada de la Empresa (región aprobada) y <b>no se usan para entrenar modelos de terceros</b>. Cada sugerencia registra modelo, versión y confianza.</div></div>
  <div class="tarjeta" style="margin-bottom:16px">
    <div class="tarjeta-cab"><h2>Inventario de capacidades</h2><span class="pequeno tenue">Apagar una capacidad no detiene la operación</span></div>
    <div class="tabla-envoltura"><table class="tabla"><thead><tr><th>Capacidad</th><th>Modelo · versión</th><th>Umbral</th><th>Aceptación humana</th><th>Última evaluación</th><th>Activa</th></tr></thead><tbody>
      ${[['Clasificación de serie y tipo', 'HU-IA-001', 'clasificador-documental 2.3', '80 %', '91 % aceptadas', 'Sesgo por área: sin hallazgos', 1], ['Extracción de metadatos', 'HU-IA-002', 'extractor-idp 1.8', '80 %', '96 % sin cambios', 'Exactitud 97,2 %', 1], ['Detección de datos personales', 'HU-IA-007 · solo eleva', 'detector-dp 1.2', '70 %', '88 % confirmadas', 'Falsos negativos 1,4 %', 1], ['Búsqueda por significado', 'HU-IA-005', 'embeddings-es 3', '—', '—', 'Prueba de fuga superada', 1], ['Asistente documental', 'HU-IA-006', 'asistente-rag 1.1', '—', '4,6 / 5', 'Inyección: 0 fugas en 500 pruebas', 1], ['Transcripción de reuniones', 'HU-IA-010', 'transcripcion-es 2', '—', 'Revisión obligatoria', 'En piloto', 0]].map(([n, h, m, u, a, ev, on]) => `<tr><td><div class="doc"><b>${n}</b><small>${h}</small></div></td><td class="mono pequeno">${m}</td><td class="num">${u}</td><td class="pequeno">${a}</td><td class="pequeno">${ev}</td><td><label class="interruptor"><span class="sr">Activar ${n}</span><input type="checkbox" ${on ? 'checked' : ''} data-ia-sw="${n}"></label></td></tr>`).join('')}
    </tbody></table></div>
  </div>
  <div class="rejilla r-3">
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Lo que la IA nunca hace</h2></div><div class="lista">
      <div><span class="ico-c error"><i data-lucide="ban"></i></span><div class="txt"><b>Eliminar o disponer</b><small>Sin excepción</small></div></div>
      <div><span class="ico-c error"><i data-lucide="ban"></i></span><div class="txt"><b>Cambiar privilegios</b><small>Ni otorgar ni revocar</small></div></div>
      <div><span class="ico-c error"><i data-lucide="ban"></i></span><div class="txt"><b>Bajar la confidencialidad</b><small>Solo puede sugerir subirla</small></div></div>
      <div><span class="ico-c error"><i data-lucide="ban"></i></span><div class="txt"><b>Ver lo que la persona no puede ver</b><small>Mismas reglas de acceso que el visor</small></div></div>
    </div></div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Decisiones asistidas · noviembre</h2></div><dl class="dl"><dt>Sugerencias</dt><dd class="num">6.412</dd><dt>Aceptadas</dt><dd class="num">5.803</dd><dt>Corregidas</dt><dd class="num">609</dd><dt>Bajo umbral</dt><dd class="num">388</dd></dl></div>
    <div class="tarjeta"><div class="tarjeta-cab"><h2>Retiro de un modelo</h2></div><p class="pequeno suave">Al apagar una capacidad, el sistema vuelve al ingreso manual sin perder datos. Cada modelo tiene ficha técnica y procedimiento de retiro.</p><button class="btn sec chico" type="button" style="margin-top:12px" data-toast="Fichas técnicas de modelos (simulado)"><i data-lucide="file-text"></i>Ver fichas técnicas</button></div>
  </div>`,
  init() { $$('[data-ia-sw]').forEach(s => s.addEventListener('change', () => tostada(`${s.dataset.iaSw}: ${s.checked ? 'activada' : 'desactivada'}. ${s.checked ? '' : 'Se vuelve al ingreso manual.'}`, s.checked ? 'ok' : 'aviso'))); }
};
