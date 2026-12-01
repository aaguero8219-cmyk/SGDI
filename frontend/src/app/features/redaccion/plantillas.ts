import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { ElementoCatalogo } from '@core/modelos';
import { NotificacionesService } from '@core/notificaciones.service';
import { Plantilla, VariablePlantilla } from '@core/produccion';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Nivel } from '@shared/nivel';

interface Form { id: string | null; codigo: string; nombre: string; descripcion: string; tipoDocumental: string; nivelAccesoSugerido: string; asuntoSugerido: string; cuerpo: string; activa: boolean; }

@Component({
  selector: 'app-plantillas',
  imports: [FormsModule, Icono, Vacio, FechaPipe, Nivel],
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
          <thead><tr><th>Plantilla</th><th>Tipo</th><th>Nivel sugerido</th><th>Estado</th><th class="ocultar-movil">Modificada</th></tr></thead>
          <tbody>
            @for (p of lista(); track p.id) {
              <tr class="fila-click" (click)="editar(p)">
                <td><div class="doc"><b><button type="button" class="enlace-fila" (click)="editar(p); $event.stopPropagation()">{{ p.nombre }}</button></b><small><span class="mono">{{ p.codigo }}</span>@if (p.descripcion) { · {{ p.descripcion }} }</small></div></td>
                <td>{{ tipo(p.tipoDocumental) }}</td>
                <td><app-nivel [codigo]="p.nivelAccesoSugerido" /></td>
                <td>@if (p.activa) { <span class="pastilla ok">Activa</span> } @else { <span class="pastilla">Inactiva</span> }</td>
                <td class="ocultar-movil pequeno">{{ p.modificadoEn | fecha }}</td>
              </tr>
            } @empty { <tr><td colspan="5"><app-vacio icono="file-text" titulo="Sin plantillas" /></td></tr> }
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
            <label class="campo"><span>Asunto sugerido</span><input name="asunto" maxlength="500" [ngModel]="f.asuntoSugerido" (ngModelChange)="campo('asuntoSugerido', $event)" /></label>
            <label class="campo"><span>Cuerpo <em>*</em></span>
              <textarea name="cuerpo" rows="14" class="editor" maxlength="50000" [ngModel]="f.cuerpo" (ngModelChange)="campo('cuerpo', $event)"></textarea>
              @if (errores()['cuerpo']) { <small class="error-campo">{{ errores()['cuerpo'] }}</small> }</label>
            <div class="chips" aria-label="Variables disponibles">
              @for (v of variables(); track v.nombre) {
                <button type="button" class="chip" [title]="v.descripcion" (click)="campo('cuerpo', f.cuerpo + llave(v.nombre))">{{ llave(v.nombre) }}</button> }
            </div>
            <label class="interruptor" style="justify-content:flex-start;flex-direction:row-reverse;gap:10px;margin-top:.8rem">
              <span>Activa (se ofrece al redactar)</span><input type="checkbox" name="activa" [ngModel]="f.activa" (ngModelChange)="campo('activa', $event)" /></label>
            @if (errores()['general']) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ errores()['general'] }}</div></div> }
          </div>
          <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
            <button class="btn" type="submit"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
        </form>
      }
    </dialog>
  `,
})
export class Plantillas {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly lista = signal<Plantilla[]>([]);
  protected readonly form = signal<Form | null>(null);
  protected readonly errores = signal<Record<string, string>>({});
  protected readonly tipos = signal<ElementoCatalogo[]>([]);
  protected readonly niveles = signal<ElementoCatalogo[]>([]);
  protected readonly variables = signal<VariablePlantilla[]>([]);

  constructor() {
    void this.catalogos.lista('tipo_documental').then((l) => this.tipos.set(l));
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l));
    void firstValueFrom(this.http.get<VariablePlantilla[]>('/api/plantillas/variables')).then((l) => this.variables.set(l));
    void this.cargar();
  }

  private async cargar(): Promise<void> {
    this.lista.set(await firstValueFrom(this.http.get<Plantilla[]>('/api/plantillas')));
  }

  protected tipo = (c: string) => this.tipos().find((t) => t.codigo === c)?.nombre ?? c;
  protected llave = (v: string) => '{' + '{' + v + '}' + '}';

  protected campo<K extends keyof Form>(k: K, v: Form[K]): void {
    this.form.update((f) => (f ? { ...f, [k]: v } : f));
  }

  protected nueva(): void {
    this.abrir({ id: null, codigo: '', nombre: '', descripcion: '', tipoDocumental: 'OFI', nivelAccesoSugerido: 'INT', asuntoSugerido: '', cuerpo: '', activa: true });
  }

  protected editar(p: Plantilla): void {
    this.abrir({ id: p.id, codigo: p.codigo, nombre: p.nombre, descripcion: p.descripcion ?? '', tipoDocumental: p.tipoDocumental, nivelAccesoSugerido: p.nivelAccesoSugerido,
      asuntoSugerido: p.asuntoSugerido ?? '', cuerpo: p.cuerpo, activa: p.activa });
  }

  private abrir(f: Form): void {
    this.errores.set({});
    this.form.set(f);
    this.dlg().nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const f = this.form();
    if (!f) return;
    const cuerpo = { ...f, id: undefined, descripcion: f.descripcion || null, asuntoSugerido: f.asuntoSugerido || null };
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
