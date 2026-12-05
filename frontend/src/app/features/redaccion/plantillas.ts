import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { CampoPlantilla, NOMBRE_TIPO_CAMPO, Plantilla, TipoCampo, VariablePlantilla } from '@core/produccion';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';
import { descargarProtegido } from '@core/documentos';
import { OficinaService } from '@core/oficina';
import { EditorOficinaComponente } from '@shared/editor-oficina';

interface CampoForm extends CampoPlantilla { opcionesTexto: string; claveManual?: boolean; }

/** Letras para distinguir variables repetidas (las variables no llevan dígitos). */
const SUFIJOS = 'bcdefghijklmnopqrstuvwxyz';

function claveLibre(base: string, usadas: Set<string>, reservadas: readonly string[]): string {
  // Si el nombre coincide con una variable del sistema ({{destinatario}}, {{fecha}}…), se le agrega «_dato».
  if (reservadas.includes(base)) base = `${base}_dato`;
  if (!usadas.has(base)) return base;
  for (const l of SUFIJOS) if (!usadas.has(`${base}_${l}`)) return `${base}_${l}`;
  return base;
}
interface Form {
  id: string | null; codigo: string; nombre: string; descripcion: string; tipoDocumental: string; nivelAccesoSugerido: string; asuntoSugerido: string; cuerpo: string; activa: boolean;
  soloCuerpo: boolean; predeterminada: boolean; requiereFirma: boolean; campos: CampoForm[];
}

/** Variable a partir del nombre del dato: minúsculas, sin tildes, con guion bajo. */
export function claveDe(etiqueta: string): string {
  return etiqueta.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z]+/g, '_').replace(/^_+|_+$/g, '').slice(0, 40) || 'dato';
}

@Component({
  selector: 'app-plantillas',
  imports: [FormsModule, Icono, Vacio, FechaPipe, Nivel, EditorOficinaComponente],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Plantillas de redacción</h1>
        <p>Modelos de oficios, memorandos y actas. Las variables entre llaves dobles se completan solas al redactar o al emitir.</p></div>
      <button class="btn" type="button" (click)="nueva()"><app-icono nombre="plus" [tam]="16" />Nueva plantilla</button>
    </div>
    <section class="tarjeta">
      <div class="tabla-envoltura">
        <table class="tabla">
          <thead><tr><th>Plantilla</th><th>Tipo</th><th>Formato</th><th>Firma</th><th>Nivel sugerido</th><th>Estado</th><th class="ocultar-movil">Modificada</th></tr></thead>
          <tbody>
            @for (p of lista(); track p.id) {
              <tr class="fila-click" (click)="editar(p)">
                <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="editar(p); $event.stopPropagation()">{{ p.nombre }}</button></b><small><span class="mono">{{ p.codigo }}</span>@if (p.descripcion) { · {{ p.descripcion }} }</small></div></td>
                <td>{{ tipo(p.tipoDocumental) }}@if (p.predeterminada) { <br /><small class="tenue">Predeterminada</small> }</td>
                <td>@if (p.soloCuerpo) { <span class="pastilla ok">Formulario</span> } @else if (p.word) { <span class="pastilla info">Word</span> } @else { <span class="pastilla">Texto</span> }
                  @if (p.soloCuerpo && p.campos?.length) { <br /><small class="tenue">{{ p.campos!.length }} dato(s)</small> }</td>
                <td>@if (p.soloCuerpo) { @if (p.requiereFirma) { <span class="pastilla info">Digital</span> } @else { <span class="pastilla">Sin firma</span> } } @else { <span class="tenue">—</span> }</td>
                <td><app-nivel [codigo]="p.nivelAccesoSugerido" /></td>
                <td>@if (p.activa) { <span class="pastilla ok">Activa</span> } @else { <span class="pastilla">Inactiva</span> }</td>
                <td class="ocultar-movil pequeno">{{ p.modificadoEn | fecha }}</td>
              </tr>
            } @empty { <tr><td colspan="7"><app-vacio icono="file-text" titulo="Sin plantillas" /></td></tr> }
          </tbody>
        </table>
      </div>
    </section>

    <dialog #dlg aria-labelledby="tit-pl" style="max-width:900px">
      @if (form(); as f) {
        <form (ngSubmit)="guardar()" novalidate>
          <div class="dlg-cab"><div><h2 id="tit-pl">{{ f.id ? 'Editar plantilla' : 'Nueva plantilla' }}</h2><p>Línea en blanco = párrafo; «- » = viñeta; **texto** = negrita.</p></div>
            <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
          <div class="dlg-cuerpo">
            <div class="rejilla-campos">
              <label class="campo"><span>Código <em>*</em></span><input name="codigo" class="mono" maxlength="40" [ngModel]="f.codigo" (ngModelChange)="campo('codigo', $event.toUpperCase())" />
                @if (errores()['codigo']) { <small class="error-campo">{{ errores()['codigo'] }}</small> }</label>
              <label class="campo"><span>Nombre <em>*</em></span><input name="nombre" maxlength="160" [ngModel]="f.nombre" (ngModelChange)="campo('nombre', $event)" /></label>
              <label class="campo"><span>Tipo documental</span>
                <select name="tipo" [ngModel]="f.tipoDocumental" (ngModelChange)="campo('tipoDocumental', $event)">
                  @for (t of tipos(); track t.codigo) { <option [value]="t.codigo">{{ t.nombre }}</option> }</select></label>
              <label class="campo"><span>Nivel sugerido</span>
                <select name="nivel" [ngModel]="f.nivelAccesoSugerido" (ngModelChange)="campo('nivelAccesoSugerido', $event)">
                  @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
            </div>
            <label class="campo"><span>Descripción</span><input name="desc" maxlength="500" [ngModel]="f.descripcion" (ngModelChange)="campo('descripcion', $event)" /></label>
            <fieldset class="opciones-modo">
              <legend>Cómo se redacta</legend>
              <label class="interruptor-linea"><input type="checkbox" name="solo" [ngModel]="f.soloCuerpo" (ngModelChange)="modoFormulario($event)" />
                <span><b>Plantilla de formulario.</b> Quien redacta llena los datos y escribe solo el cuerpo con su formato; el sistema lo inserta en
                  <span class="mono">{{ llave('cuerpo') }}</span>, con el encabezado y el pie de la plantilla, y arma el documento para revisarlo.</span></label>
              @if (f.soloCuerpo) {
                <label class="interruptor-linea"><input type="checkbox" name="firma" [ngModel]="f.requiereFirma" (ngModelChange)="campo('requiereFirma', $event)" />
                  <span><b>Lleva firma digital.</b> Se firma con el certificado de firma digital (tarjeta o RÚBRICA) antes de enviarse a sus destinos.</span></label>
                <label class="interruptor-linea"><input type="checkbox" name="pred" [ngModel]="f.predeterminada" (ngModelChange)="campo('predeterminada', $event)" />
                  <span><b>Predeterminada</b> para «{{ tipo(f.tipoDocumental) }}»: es la que se usa al elegir ese tipo documental.</span></label>
              }
            </fieldset>
            @if (f.soloCuerpo) {
              <div class="pila" style="gap:.5rem">
                <div class="fila-btn" style="justify-content:space-between"><b class="pequeno">Datos propios del tipo documental</b>
                  <button class="btn sec chico" type="button" (click)="agregarCampo()" [disabled]="f.campos.length >= 30"><app-icono nombre="plus" [tam]="14" />Agregar dato</button></div>
                <p class="pequeno tenue" style="margin:0">Se piden al redactar y se escriben en la plantilla donde ponga su variable. Una línea como «Referencia: {{ llave('referencia') }}» se quita sola si el dato queda vacío.</p>
                <div class="campos-plantilla">
                  @for (c of f.campos; track $index; let i = $index) {
                    <div class="campo-def">
                      <label class="campo"><span>Nombre del dato</span><input [name]="'ce' + i" maxlength="80" [ngModel]="c.etiqueta" (ngModelChange)="cambiarCampo(i, 'etiqueta', $event)" /></label>
                      <label class="campo"><span>Variable</span><input [name]="'cc' + i" class="mono" maxlength="40" [ngModel]="c.clave" (ngModelChange)="cambiarCampo(i, 'clave', $event)" /></label>
                      <label class="campo"><span>Tipo</span>
                        <select [name]="'ct' + i" [ngModel]="c.tipo" (ngModelChange)="cambiarCampo(i, 'tipo', $event)">
                          @for (t of tiposCampo; track t) { <option [value]="t">{{ nombreTipoCampo[t] }}</option> }</select></label>
                      <label class="interruptor-linea" style="padding-bottom:.5rem"><input type="checkbox" [name]="'co' + i" [ngModel]="c.obligatorio" (ngModelChange)="cambiarCampo(i, 'obligatorio', $event)" /> Obligatorio</label>
                      <span class="fila-btn" style="padding-bottom:.2rem">
                        <button class="btn fantasma chico" type="button" (click)="moverCampo(i, -1)" [disabled]="i === 0" aria-label="Subir el dato"><app-icono nombre="chevron-up" [tam]="14" /></button>
                        <button class="btn fantasma chico" type="button" (click)="moverCampo(i, 1)" [disabled]="i === f.campos.length - 1" aria-label="Bajar el dato"><app-icono nombre="chevron-down" [tam]="14" /></button>
                        <button class="btn fantasma chico" type="button" (click)="quitarCampo(i)" [attr.aria-label]="'Quitar el dato ' + c.etiqueta"><app-icono nombre="trash-2" [tam]="14" /></button>
                        <button class="chip" type="button" [title]="'Insertar ' + llave(c.clave) + ' en el cuerpo de texto'" (click)="campo('cuerpo', f.cuerpo + llave(c.clave))">{{ llave(c.clave) }}</button>
                      </span>
                      @if (c.tipo === 'Lista') {
                        <label class="campo ancho"><span>Opciones (una por línea)</span>
                          <textarea [name]="'cl' + i" rows="3" [ngModel]="c.opcionesTexto" (ngModelChange)="cambiarCampo(i, 'opcionesTexto', $event)"></textarea></label>
                      }
                      <label class="campo ancho"><span class="sr">Ayuda</span><input [name]="'ca' + i" maxlength="300" placeholder="Ayuda para quien redacta (opcional)" [ngModel]="c.ayuda ?? ''" (ngModelChange)="cambiarCampo(i, 'ayuda', $event)" /></label>
                    </div>
                  } @empty { <p class="pequeno tenue" style="margin:0">Sin datos propios: solo se piden título, destinatarios y asunto.</p> }
                </div>
                @if (errores()['campos']) { <small class="error-campo">{{ errores()['campos'] }}</small> }
              </div>
            }
            <label class="campo"><span>Asunto sugerido</span><input name="asunto" maxlength="500" [ngModel]="f.asuntoSugerido" (ngModelChange)="campo('asuntoSugerido', $event)" /></label>
            <label class="campo"><span>{{ f.soloCuerpo ? 'Diseño de respaldo (sin documento de Word)' : 'Cuerpo' }} <em>*</em></span>
              <textarea name="cuerpo" rows="14" class="editor" maxlength="50000" [ngModel]="f.cuerpo" (ngModelChange)="campo('cuerpo', $event)"></textarea>
              @if (errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpo'] }}</small> }</label>
            <div class="chips" aria-label="Variables disponibles">
              @for (v of variables(); track v.nombre) {
                <button type="button" class="chip" [title]="v.descripcion" (click)="campo('cuerpo', f.cuerpo + llave(v.nombre))">{{ llave(v.nombre) }}</button> }
              @if (f.soloCuerpo) { <button type="button" class="chip" title="Donde va el cuerpo que escribe la persona" (click)="campo('cuerpo', f.cuerpo + llave('cuerpo'))">{{ llave('cuerpo') }}</button> }
            </div>
            @if (f.id) {
              <fieldset class="pila" style="gap:8px;margin-top:1rem;border:1px solid var(--borde);border-radius:var(--r-md);padding:.8rem 1rem">
                <legend style="font-weight:600;font-size:.85rem;padding:0 .3rem">Documento de Word</legend>
                @if (esWord(f.id)) {
                  <p class="pequeno" style="margin:0">Los borradores nuevos de esta plantilla parten de su documento de Word (membrete, estilos y variables). El cuerpo de texto de arriba queda como respaldo.</p>
                  <div class="fila-btn">
                    @if (oficina.disponible()) { <button class="btn chico" type="button" (click)="abrirEditor(f.id)"><app-icono nombre="pen-line" [tam]="14" />Editar en el navegador</button> }
                    <button class="btn sec chico" type="button" (click)="descargar(f.id, f.nombre)"><app-icono nombre="download" [tam]="14" />Descargar .docx</button>
                    <label class="btn sec chico"><app-icono nombre="upload" [tam]="14" />Reemplazar .docx
                      <input type="file" accept=".docx" hidden (change)="subir(f.id, $any($event.target))" /></label>
                    <button class="btn fantasma chico" type="button" (click)="quitarWord(f.id)">Volver a texto</button>
                  </div>
                } @else {
                  <p class="pequeno" style="margin:0">Diseñe la plantilla en Word, con logotipo, encabezado, pie, tablas y estilos. Escriba las variables entre llaves dobles,
                    por ejemplo <span class="mono">{{ llave('destinatario') }}</span>, y <span class="mono">{{ llave('bloque_firma') }}</span> donde debe ir la firma.
                    @if (f.soloCuerpo) { Ponga <span class="mono">{{ llave('cuerpo') }}</span> solo en un párrafo, con la fuente y el espaciado que debe tener el texto: cada párrafo del cuerpo toma ese formato. }</p>
                  <div class="fila-btn">
                    @if (oficina.disponible()) { <button class="btn chico" type="button" (click)="disenar(f.id)"><app-icono nombre="pen-line" [tam]="14" />Diseñar en el navegador</button> }
                    <label class="btn sec chico"><app-icono nombre="upload" [tam]="14" />Subir .docx desde Word
                      <input type="file" accept=".docx" hidden (change)="subir(f.id, $any($event.target))" /></label>
                  </div>
                }
                @if (errores()['archivo']) { <small class="error-campo">{{ errores()['archivo'] }}</small> }
              </fieldset>
            }
            <label class="interruptor" style="justify-content:flex-start;flex-direction:row-reverse;gap:10px;margin-top:.8rem">
              <span>Activa (se ofrece al redactar)</span><input type="checkbox" name="activa" [ngModel]="f.activa" (ngModelChange)="campo('activa', $event)" /></label>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>

    <dialog #dlgWord aria-label="Editor de la plantilla" class="dlg-editor" (close)="editorPlantilla.set(null)">
      @if (editorPlantilla(); as id) {
        <app-editor-oficina [url]="'/api/plantillas/' + id + '/word/editor'">
          <button class="btn chico" type="button" (click)="dlgWord.close()"><app-icono nombre="check" [tam]="14" />Listo</button>
        </app-editor-oficina>
      }
    </dialog>
  `,
})
export class Plantillas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dlgWord = viewChild.required<ElementRef<HTMLDialogElement>>('dlgWord');
  protected readonly oficina = inject(OficinaService);
  protected readonly editorPlantilla = signal<string | null>(null);
  protected readonly lista = signal<Plantilla[]>([]);
  protected readonly form = signal<Form | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly variables = signal<VariablePlantilla[]>([]);
  /** Variables del sistema que un dato propio no puede ocupar. */
  private readonly reservadas = computed(() => ['cuerpo', 'bloque_firma', ...this.variables().map((v) => v.nombre)]);
  protected readonly tiposCampo: TipoCampo[] = ['Texto', 'TextoLargo', 'Fecha', 'Numero', 'Lista'];
  protected readonly nombreTipoCampo = NOMBRE_TIPO_CAMPO;

  constructor() {
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void firstValueFrom(this.http.get<VariablePlantilla[]>('/api/plantillas/variables')).then((l) => this.variables.set(l));
    void this.cargar();
    void this.oficina.estado();
  }

  protected esWord = (id: string) => !!this.lista().find((p) => p.id === id)?.word;

  protected abrirEditor(id: string): void {
    this.editorPlantilla.set(id);
    this.dlgWord().nativeElement.showModal();
  }

  protected async disenar(id: string): Promise<void> {
    try {
      await firstValueFrom(this.http.post(`/api/plantillas/${id}/word`, {}));
      await this.cargar();
      this.abrirEditor(id);
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  protected async subir(id: string, entrada: HTMLInputElement): Promise<void> {
    const archivo = entrada.files?.[0];
    entrada.value = '';
    if (!archivo) return;
    const datos = new FormData();
    datos.append('archivo', archivo);
    try {
      await firstValueFrom(this.http.put(`/api/plantillas/${id}/word`, datos));
      this.errores.update((e) => ({ ...e, archivo: '' }));
      this.avisos.ok('Documento de Word de la plantilla cargado.');
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.update((x) => ({ ...x, archivo: c['archivo'] ?? mensajeError(e) }));
    }
  }

  protected async descargar(id: string, nombre: string): Promise<void> {
    try { await descargarProtegido(this.http, `/api/plantillas/${id}/word`, `${nombre}.docx`); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async quitarWord(id: string): Promise<void> {
    if (!confirm('¿Quitar el documento de Word? Los borradores nuevos usarán el cuerpo de texto.')) return;
    try {
      await firstValueFrom(this.http.delete(`/api/plantillas/${id}/word`));
      await this.cargar();
    } catch (e) {
      this.avisos.error(mensajeError(e));
    }
  }

  private async cargar(): Promise<void> {
    this.lista.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas')));
  }

  protected tipo = (c: string) => this.tipos().find((t) => t.codigo === c)?.nombre ?? c;
  protected llave = (v: string) => '{' + '{' + v + '}' + '}';

  protected campo<K extends keyof Form>(k: K, v: Form[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  /** Al pasar a formulario, el cuerpo de respaldo trae los datos y el lugar del cuerpo. */
  protected modoFormulario(v: boolean): void {
    this.form.update((f) => {
      if (!f) return f;
      const cuerpo = v && !f.cuerpo.includes(this.llave('cuerpo')) ? this.cuerpoBase(f.campos) + (f.cuerpo.trim() ? '\n\n' + f.cuerpo : '') : f.cuerpo;
      return { ...f, soloCuerpo: v, cuerpo };
    });
  }

  private cuerpoBase(campos: CampoPlantilla[]): string {
    return campos.map((c) => `**${c.etiqueta}:** ${this.llave(c.clave)}\n\n`).join('') + this.llave('cuerpo');
  }

  protected agregarCampo(): void {
    this.form.update((f) => {
      if (!f) return f;
      const usadas = new Set(f.campos.map((c) => c.clave));
      const n = f.campos.length + 1;
      return { ...f, campos: [...f.campos, { clave: claveLibre('dato', usadas, this.reservadas()), etiqueta: `Dato ${n}`, tipo: 'Texto', obligatorio: false, ayuda: null, opciones: null, opcionesTexto: '' }] };
    });
  }

  protected cambiarCampo<K extends keyof CampoForm>(i: number, k: K, v: CampoForm[K]): void {
    this.form.update((f) => {
      if (!f) return f;
      const campos = f.campos.map((c, j) => {
        if (j !== i) return c;
        const nuevo = { ...c, [k]: v };
        // La variable sigue al nombre mientras no se haya cambiado a mano.
        if (k === 'etiqueta' && !c.claveManual)
          nuevo.clave = claveLibre(claveDe(String(v)), new Set(f.campos.filter((_, x) => x !== i).map((o) => o.clave)), this.reservadas());
        if (k === 'clave') { nuevo.clave = String(v).toLowerCase().replace(/[^a-z_]/g, ''); nuevo.claveManual = true; }
        return nuevo;
      });
      return { ...f, campos };
    });
  }

  protected moverCampo(i: number, d: number): void {
    this.form.update((f) => {
      if (!f) return f;
      const campos = [...f.campos];
      [campos[i], campos[i + d]] = [campos[i + d], campos[i]];
      return { ...f, campos };
    });
  }

  protected quitarCampo(i: number): void {
    this.form.update((f) => (f ? { ...f, campos: f.campos.filter((_, j) => j !== i) } : f));
  }

  protected nueva(): void {
    this.abrir({ id: null, codigo: '', nombre: '', descripcion: '', tipoDocumental: 'OFI', nivelAccesoSugerido: 'INT', asuntoSugerido: '', cuerpo: this.llave('cuerpo'), activa: true,
      soloCuerpo: true, predeterminada: false, requiereFirma: true, campos: [] });
  }

  protected editar(p: Plantilla): void {
    this.abrir({ id: p.id, codigo: p.codigo, nombre: p.nombre, descripcion: p.descripcion ?? '', tipoDocumental: p.tipoDocumental, nivelAccesoSugerido: p.nivelAccesoSugerido,
      asuntoSugerido: p.asuntoSugerido ?? '', cuerpo: p.cuerpo, activa: p.activa, soloCuerpo: !!p.soloCuerpo, predeterminada: !!p.predeterminada,
      requiereFirma: p.requiereFirma ?? true, campos: (p.campos ?? []).map((c) => ({ ...c, opcionesTexto: (c.opciones ?? []).join('\n'), claveManual: c.clave !== claveDe(c.etiqueta) })) });
  }

  private abrir(f: Form): void {
    this.errores.set({});
    this.form.set(f);
    this.dlg().nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    const campos = f.campos.map((c) => ({
      clave: c.clave, etiqueta: c.etiqueta.trim(), tipo: c.tipo, obligatorio: c.obligatorio, ayuda: c.ayuda?.trim() || null,
      opciones: c.tipo === 'Lista' ? c.opcionesTexto.split('\n').map((o) => o.trim()).filter(Boolean) : null,
    }));
    const cuerpo = { ...f, id: undefined, descripcion: f.descripcion || null, asuntoSugerido: f.asuntoSugerido || null, campos };
    try {
      if (f.id) await firstValueFrom(this.http.put(`/api/plantillas/${f.id}`, cuerpo));
      else await firstValueFrom(this.http.post('/api/plantillas', cuerpo));
      this.dlg().nativeElement.close();
      this.avisos.ok('Plantilla guardada.');
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      this.errores.set(Object.keys(c).length ? c : { general: mensajeError(e) });
    }
  }
}
