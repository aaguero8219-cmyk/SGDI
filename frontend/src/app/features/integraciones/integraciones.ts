import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';

import { preguntar } from '@shared/pregunta';
interface Ajuste {
  clave: string; grupo: string; campo: string; nombre: string; tipo: string; valor: string | null; secreto: boolean; configurado: boolean;
  origen: 'Pantalla' | 'Archivo del servidor' | 'Sin configurar'; ayuda: string | null; opciones: string | null; destino: boolean; porDefecto: string | null;
  modificadoEn: string | null; enUso: string | null;
}
interface Grupo { codigo: string; titulo: string; descripcion: string; icono: string; ajustes: Ajuste[]; }
interface ResultadoPrueba { ok: boolean; detalle: string; milisegundos: number; }

const TITULOS: Record<string, [string, string, string]> = {
  'Correo:Smtp': ['Correo saliente (SMTP)', 'Avisos por correo y resumen diario.', 'mail'],
  'Almacenamiento:SistemaArchivos': ['Sistema de archivos / NAS', 'Carpeta local o recurso compartido donde se guardan los archivos cifrados.', 'hard-drive'],
  'Almacenamiento:S3': ['Amazon S3 o compatible', 'Almacenamiento de objetos para los archivos cifrados.', 'archive'],
  'Almacenamiento:AzureBlob': ['Azure Blob Storage', 'Contenedor de Azure para los archivos cifrados: repositorio principal o copia fuera de línea.', 'cloud'],
  'Almacenamiento:SharePoint': ['SharePoint Online', 'Biblioteca de SharePoint por Microsoft Graph (permiso Sites.Selected).', 'building-2'],
  'Office:Microsoft365': ['Edición en línea (Microsoft 365)', 'Word, Excel y PowerPoint para la web: la copia de trabajo vive en una biblioteca de SharePoint mientras se edita.', 'pen-line'],
  'Migracion:SharePoint': ['Migración desde SharePoint', 'Lectura de un sitio de SharePoint para traer sus carpetas como expedientes (Administración › Migración de datos). Solo lee.', 'folder-input'],
  'Migracion:Carpeta': ['Migración desde carpeta de red', 'Carpeta de red o NAS montada en el servidor para traer sus carpetas como expedientes (Administración › Migración de datos). Solo lee.', 'folder-open'],
  'Ia:AzureOpenAI': ['Inteligencia artificial (Azure OpenAI)', 'Resúmenes, sugerencias de clasificación y búsqueda por significado. Solo se envían documentos públicos o de uso interno.', 'compass'],
  Transcripcion: ['Transcripción de audio', 'Transcribe la grabación de las sesiones para redactar el acta: Azure AI Speech, Azure OpenAI o un servidor propio con Whisper. La Secretaría revisa todo antes de incorporarlo.', 'captions'],
  FirmaDigital: ['Servicio de firma digital', 'Servicio interno que arma y valida las firmas PAdES.', 'shield-check'],
  Rubrica: ['RÚBRICA (firma digital)', 'Ingreso y firma de documentos con la tarjeta de firma digital en RÚBRICA. El dominio es parametrizable (por omisión firma.crinnovasoft.com).', 'fingerprint'],
};

/**
 * Integraciones configurables desde la pantalla. Los secretos no se muestran nunca: un campo secreto vacío conserva el
 * guardado, salvo que cambie el destino (servidor, URL, autoridad), en cuyo caso hay que volver a escribirlo.
 */
@Component({
  selector: 'app-integraciones',
  imports: [FormsModule, Icono, FechaPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Integraciones</h1>
        <p>Correo, almacenamiento, proveedores de identidad y servicio de firma. Lo guardado aquí tiene prioridad sobre la configuración del servidor;
          los secretos se cifran y no se vuelven a mostrar. Las llaves maestras de cifrado y de sello no se administran aquí.</p></div>
    </div>
    @if (error()) { <div class="aviso-banda error"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
    <div class="pila">
      @for (g of grupos(); track g.codigo) {
        <section class="tarjeta">
          <div class="tarjeta-cab fila-entre">
            <div><h2><app-icono [nombre]="g.icono" [tam]="18" /> {{ g.titulo }}</h2><p>{{ g.descripcion }}</p></div>
            <span class="pastilla" [class.ok]="estadoGrupo(g) === 'Pantalla'" [class.aviso]="estadoGrupo(g) === 'Sin configurar'">{{ estadoGrupo(g) }}</span>
          </div>
          <div class="rejilla-ajustes">
            @for (a of g.ajustes; track a.clave) {
              <label class="campo">
                <span>{{ a.nombre }} @if (a.destino) { <small class="tenue" title="Si cambia, hay que volver a escribir los secretos">· destino</small> }</span>
                @switch (a.tipo) {
                  @case ('Booleano') {
                    <select [name]="a.clave" [ngModel]="valor(a)" (ngModelChange)="cambiar(a, $event)"><option value="">—</option><option value="true">Sí</option><option value="false">No</option></select>
                  }
                  @case ('Lista') {
                    <select [name]="a.clave" [ngModel]="valor(a)" (ngModelChange)="cambiar(a, $event)"><option value="">—</option>
                      @for (o of (a.opciones ?? '').split('|'); track o) { <option [value]="o">{{ o }}</option> }</select>
                  }
                  @case ('Secreto') {
                    <input type="password" autocomplete="new-password" [name]="a.clave" [placeholder]="a.configurado ? '•••••• configurado (vacío = conservar)' : 'Sin configurar'"
                      [ngModel]="valor(a)" (ngModelChange)="cambiar(a, $event)" [attr.aria-invalid]="!!errores()[a.clave]" />
                  }
                  @default {
                    <input [type]="a.tipo === 'Entero' ? 'number' : 'text'" [name]="a.clave" [placeholder]="a.porDefecto ?? ''" [ngModel]="valor(a)" (ngModelChange)="cambiar(a, $event)"
                      [attr.aria-invalid]="!!errores()[a.clave]" spellcheck="false" />
                  }
                }
                @if (errores()[a.clave]) { <small class="error-campo">{{ errores()[a.clave] }}</small> }
                @else if (a.enUso && !valor(a)) { <small class="ayuda en-uso">En uso: <strong>{{ a.enUso }}</strong> (tomado de la cadena de conexión)</small> }
                @else if (a.ayuda) { <small class="ayuda">{{ a.ayuda }}</small> }
              </label>
            }
          </div>
          @if (pruebas()[g.codigo]; as p) {
            <div class="aviso-banda pequeno" [class.ok]="p.ok" [class.error]="!p.ok" style="margin-top:.8rem">
              <app-icono [nombre]="p.ok ? 'circle-check' : 'circle-alert'" /><div>{{ p.detalle }} <span class="tenue">({{ p.milisegundos }} ms)</span></div></div>
          }
          <div class="fila-btn" style="margin-top:1rem">
            <button class="btn" type="button" (click)="guardar(g)" [disabled]="!cambiosEn(g) || ocupado()"><app-icono nombre="save" [tam]="16" />Guardar</button>
            <button class="btn sec" type="button" (click)="probar(g)" [disabled]="ocupado()"><app-icono nombre="refresh-cw" [tam]="16" [class.giro]="probando() === g.codigo" />Probar conexión</button>
            @if (estadoGrupo(g) === 'Pantalla') {
              <button class="btn fantasma" type="button" (click)="quitar(g)" [disabled]="ocupado()"><app-icono nombre="undo-2" [tam]="16" />Volver a la configuración del servidor</button>
            }
            @if (ultimaModificacion(g); as m) { <span class="pequeno tenue">Modificado {{ m | fecha }}</span> }
          </div>
        </section>
      }
      <section class="tarjeta">
        <div class="tarjeta-cab"><div><h2><app-icono nombre="log-in" [tam]="18" /> Agregar proveedor de identidad (OpenID Connect)</h2>
          <p>Entra ID, Google Workspace, Keycloak u otro. Escriba un identificador corto (minúsculas y guiones) y complete sus datos.</p></div></div>
        <div class="fila-form">
          <label class="campo"><span>Identificador</span><input name="nuevoOidc" placeholder="entra-id" maxlength="30" [ngModel]="nuevoOidc()" (ngModelChange)="nuevoOidc.set($event.toLowerCase())" /></label>
          <button class="btn sec" type="button" (click)="agregarOidc()" [disabled]="!idValido()"><app-icono nombre="plus" [tam]="16" />Agregar</button>
        </div>
      </section>
    </div>
  `,
})
export class Integraciones {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  protected readonly ajustes = signal<Ajuste[]>([]);
  protected readonly editados = signal<Record<string, string>>({});
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly pruebas = signal<Record<string, ResultadoPrueba>>({});
  protected readonly probando = signal<string | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');
  protected readonly nuevoOidc = signal('');
  private readonly oidcNuevos = signal<string[]>([]);
  protected readonly idValido = computed(() => /^[a-z0-9][a-z0-9-]{1,29}$/.test(this.nuevoOidc()));

  protected readonly grupos = computed<Grupo[]>(() => {
    const porGrupo = new Map<string, Ajuste[]>();
    for (const a of this.ajustes()) porGrupo.set(a.grupo, [...(porGrupo.get(a.grupo) ?? []), a]);
    for (const id of this.oidcNuevos()) {
      const g = `Autenticacion:Oidc:Proveedores:${id}`;
      if (porGrupo.has(g)) continue;
      const plantilla = [...porGrupo.entries()].find(([k]) => k.startsWith('Autenticacion:Oidc:Proveedores:'))?.[1];
      porGrupo.set(g, (plantilla ?? []).map((a) => ({ ...a, clave: `${g}:${a.campo}`, grupo: g, valor: null, configurado: false, origen: 'Sin configurar' as const, modificadoEn: null })));
    }
    return [...porGrupo.entries()].map(([codigo, ajustes]) => {
      const oidc = codigo.startsWith('Autenticacion:Oidc:Proveedores:');
      const [titulo, descripcion, icono] = oidc
        ? [`Proveedor de identidad «${codigo.split(':').pop()}»`, 'Ingreso con OpenID Connect (código con PKCE).', 'log-in']
        : TITULOS[codigo] ?? [codigo, '', 'settings'];
      return { codigo, titulo, descripcion, icono, ajustes };
    });
  });

  constructor() {
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    try {
      this.ajustes.set(await firstValueFrom(this.http.get<Ajuste[]>('/api/integraciones')));
      this.editados.set({});
    } catch (e) {
      this.error.set(mensajeError(e, 'No se pudieron cargar las integraciones.'));
    }
  }

  protected valor(a: Ajuste): string {
    const e = this.editados();
    return a.clave in e ? e[a.clave] : a.secreto ? '' : a.valor ?? '';
  }

  protected cambiar(a: Ajuste, v: string | number): void {
    this.editados.update((e) => ({ ...e, [a.clave]: String(v ?? '') }));
    this.errores.update((e) => { const c = { ...e }; delete c[a.clave]; return c; });
  }

  protected cambiosEn(g: Grupo): boolean {
    return g.ajustes.some((a) => a.clave in this.editados());
  }

  private valoresDe(g: Grupo, todos: boolean): Record<string, string | null> {
    const e = this.editados();
    const r: Record<string, string | null> = {};
    // Al guardar se envía el grupo completo para que el servidor detecte si cambió el destino.
    for (const a of g.ajustes) if (a.clave in e || (todos && !a.secreto)) r[a.clave] = a.clave in e ? e[a.clave] : a.valor;
    return r;
  }

  protected estadoGrupo(g: Grupo): string {
    if (g.ajustes.some((a) => a.origen === 'Pantalla')) return 'Pantalla';
    return g.ajustes.some((a) => a.origen === 'Archivo del servidor') ? 'Archivo del servidor' : 'Sin configurar';
  }

  protected ultimaModificacion(g: Grupo): string | null {
    return g.ajustes.map((a) => a.modificadoEn).filter((x): x is string => !!x).sort().pop() ?? null;
  }

  protected async guardar(g: Grupo): Promise<void> {
    if (g.codigo === 'Almacenamiento:SistemaArchivos' && 'Almacenamiento:SistemaArchivos:Ruta' in this.editados()
      && !await preguntar('¿Cambiar la ruta del NAS? Los archivos guardados en la anterior quedan inaccesibles hasta que se copien a la nueva.', { aceptar: 'Cambiar ruta' })) return;
    this.ocupado.set(true);
    try {
      await firstValueFrom(this.http.put('/api/integraciones', { valores: this.valoresDe(g, true) }));
      this.avisos.ok('Integración guardada y aplicada.');
      this.pruebas.update((p) => { const c = { ...p }; delete c[g.codigo]; return c; });
      await this.cargar();
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    } finally {
      this.ocupado.set(false);
    }
  }

  protected async probar(g: Grupo): Promise<void> {
    this.probando.set(g.codigo);
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<ResultadoPrueba>('/api/integraciones/probar', { grupo: g.codigo, valores: this.valoresDe(g, false) }));
      this.pruebas.update((p) => ({ ...p, [g.codigo]: r }));
    } catch (e) {
      this.errores.set(erroresCampo(e));
      this.avisos.error(mensajeError(e));
    } finally {
      this.probando.set(null);
      this.ocupado.set(false);
    }
  }

  protected async quitar(g: Grupo): Promise<void> {
    if (!await preguntar('¿Quitar lo guardado en pantalla para esta integración? Volverá a regir la configuración del servidor (si la hay).')) return;
    try {
      await firstValueFrom(this.http.delete(`/api/integraciones/${encodeURIComponent(g.codigo)}`));
      this.avisos.ok('Se volvió a la configuración del servidor.');
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected agregarOidc(): void {
    this.oidcNuevos.update((l) => [...new Set([...l, this.nuevoOidc()])]);
    if (!this.ajustes().some((a) => a.grupo.startsWith('Autenticacion:Oidc:Proveedores:'))) {
      // Sin proveedores previos: se pide al servidor la plantilla de campos creando el grupo con su nombre.
      const g = `Autenticacion:Oidc:Proveedores:${this.nuevoOidc()}`;
      this.editados.update((e) => ({ ...e, [`${g}:Nombre`]: this.nuevoOidc() }));
      void firstValueFrom(this.http.put('/api/integraciones', { valores: { [`${g}:Nombre`]: this.nuevoOidc() } })).then(() => this.cargar());
    }
    this.nuevoOidc.set('');
  }
}
