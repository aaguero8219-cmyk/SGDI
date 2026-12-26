import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, OnInit, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { CatalogosService } from '@core/documentos';
import { FuentesService } from '@core/fuentes';
import { mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { FechaPipe, Vacio } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { preguntar } from '@shared/pregunta';
import { Selector } from '@shared/selector';

interface Buzon {
  id: string; nombre: string; servidor: string; puerto: number; ssl: boolean; usuario: string; carpeta: string; carpetaCapturados: string | null;
  responsableId: string; responsable: string | null; nivelAcceso: string; serie: string; tipoDocumental: string | null; archivarPorNumero: boolean;
  remitentes: string | null; activo: boolean; ultimaRevision: string | null; ultimoError: string | null; capturados: number;
}
interface Formulario {
  nombre: string; servidor: string; puerto: number; ssl: boolean; usuario: string; contrasena: string; carpeta: string; carpetaCapturados: string;
  responsableId: string; nivelAcceso: string; serie: string; tipoDocumental: string; archivarPorNumero: boolean; remitentes: string; activo: boolean;
}
const VACIO: Formulario = {
  nombre: '', servidor: 'outlook.office365.com', puerto: 993, ssl: true, usuario: '', contrasena: '', carpeta: 'INBOX', carpetaCapturados: 'SGDI',
  responsableId: '', nivelAcceso: 'INT', serie: '', tipoDocumental: '', archivarPorNumero: true, remitentes: '', activo: true,
};

/**
 * Buzones de captura automática: el sistema lee por IMAP los correos nuevos y los registra como documentos, en el expediente
 * cuyo número trae el asunto o el cuerpo; lo urgente se marca y se avisa a la persona responsable.
 */
@Component({
  selector: 'app-buzones',
  imports: [FormsModule, Icono, FechaPipe, Vacio, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja">Administración</div><h1>Buzones de captura</h1>
        <p>Correos que entran solos al sistema: cada 10 minutos se registran los mensajes nuevos con sus adjuntos, se archivan en el expediente cuyo número traen y se avisa lo urgente.</p></div>
      <div class="fila-btn"><button class="btn" type="button" (click)="nuevo()"><app-icono nombre="plus" [tam]="16" />Agregar buzón</button></div>
    </div>

    <section class="tarjeta">
      <div class="tabla-envoltura"><table class="tabla">
        <thead><tr><th>Buzón</th><th>Archiva en</th><th>Responsable</th><th>Última revisión</th><th>Capturados</th><th></th></tr></thead>
        <tbody>
          @for (b of buzones(); track b.id) {
            <tr>
              <td><b>{{ b.nombre }}</b>@if (!b.activo) { <span class="pastilla">pausado</span> }<br /><small class="tenue">{{ b.usuario }} · {{ b.servidor }}</small></td>
              <td>{{ b.archivarPorNumero ? 'Expediente por número; si no, ' : '' }}serie {{ b.serie }}<br /><small class="tenue">Nivel {{ b.nivelAcceso }}</small></td>
              <td>{{ b.responsable ?? '—' }}</td>
              <td>{{ b.ultimaRevision ? (b.ultimaRevision | fecha) : 'Nunca' }}
                @if (b.ultimoError) { <br /><small style="color:var(--error)">{{ b.ultimoError }}</small> }</td>
              <td>{{ b.capturados }}</td>
              <td class="fila-btn">
                <button class="btn sec chico" type="button" (click)="revisar(b)" [disabled]="ocupado()"><app-icono nombre="refresh-cw" [tam]="14" />Revisar ahora</button>
                <button class="btn fantasma chico" type="button" (click)="editar(b)">Editar</button>
                <button class="btn fantasma chico" type="button" (click)="quitar(b)" [attr.aria-label]="'Quitar ' + b.nombre"><app-icono nombre="trash-2" [tam]="14" /></button>
              </td>
            </tr>
          } @empty { <tr><td colspan="6"><app-vacio icono="inbox" titulo="Sin buzones" texto="Agregue el buzón de correspondencia de la institución para que los correos entren solos." /></td></tr> }
        </tbody>
      </table></div>
    </section>

    <dialog #dlg aria-labelledby="tit-buzon">
      <form (ngSubmit)="guardar()" novalidate>
        <div class="dlg-cab"><h2 id="tit-buzon">{{ editando() ? 'Editar buzón' : 'Agregar buzón' }}</h2></div>
        <div class="dlg-cuerpo">
          <div class="rejilla-campos" style="grid-template-columns:repeat(auto-fit,minmax(240px,1fr))">
            <label class="campo" style="grid-column:1/-1"><span>Nombre <em>*</em></span><input name="nombre" maxlength="120" placeholder="Correspondencia" [ngModel]="f().nombre" (ngModelChange)="campo('nombre', $event)" /></label>
            <label class="campo"><span>Servidor IMAP <em>*</em></span><input name="servidor" maxlength="200" [ngModel]="f().servidor" (ngModelChange)="campo('servidor', $event)" /></label>
            <label class="campo"><span>Puerto</span><input type="number" name="puerto" [ngModel]="f().puerto" (ngModelChange)="campo('puerto', +$event)" /></label>
            <label class="campo"><span>Usuario (correo) <em>*</em></span><input name="usuario" maxlength="254" autocomplete="off" [ngModel]="f().usuario" (ngModelChange)="campo('usuario', $event)" /></label>
            <label class="campo"><span>Contraseña de aplicación @if (!editando()) { <em>*</em> }</span><input type="password" name="contrasena" autocomplete="new-password" maxlength="500" [ngModel]="f().contrasena" (ngModelChange)="campo('contrasena', $event)" />
              <small class="ayuda">@if (editando()) { Vacía: se conserva la actual. } Se guarda cifrada.</small></label>
            <label class="campo"><span>Carpeta a revisar</span><input name="carpeta" maxlength="200" [ngModel]="f().carpeta" (ngModelChange)="campo('carpeta', $event)" /></label>
            <label class="campo"><span>Mover lo capturado a</span><input name="destino" maxlength="200" [ngModel]="f().carpetaCapturados" (ngModelChange)="campo('carpetaCapturados', $event)" /><small class="ayuda">Vacía: solo se marca como leído.</small></label>
            <label class="campo" style="grid-column:1/-1"><span>Responsable <em>*</em></span>
              <app-selector name="responsable" [fuente]="personas" placeholder="Busque a la persona" [ngModel]="f().responsableId" (ngModelChange)="campo('responsableId', $event ?? '')" />
              <small class="ayuda">Los documentos se registran a su nombre y con su acceso; recibe los avisos de lo capturado y de lo urgente.</small></label>
            <label class="campo"><span>Serie para lo suelto <em>*</em></span>
              <app-selector name="serie" [fuente]="series" placeholder="Busque la serie" [ngModel]="f().serie" (ngModelChange)="campo('serie', $event ?? '')" /></label>
            <label class="campo"><span>Nivel de acceso</span><select name="nivel" [ngModel]="f().nivelAcceso" (ngModelChange)="campo('nivelAcceso', $event)">
              @for (n of niveles(); track n.codigo) { <option [value]="n.codigo">{{ n.nombre }}</option> }</select></label>
            <label class="campo" style="grid-column:1/-1"><span>Remitentes aceptados</span><input name="remitentes" maxlength="1000" placeholder="Vacío: cualquiera. Ej.: poder-judicial.go.cr, cgr.go.cr" [ngModel]="f().remitentes" (ngModelChange)="campo('remitentes', $event)" /></label>
          </div>
          <label class="interruptor" style="justify-content:flex-start;margin-top:.6rem"><input type="checkbox" name="porNumero" [ngModel]="f().archivarPorNumero" (ngModelChange)="campo('archivarPorNumero', $event)" /><span>Archivar en el expediente cuyo número traiga el asunto o el cuerpo</span></label>
          <label class="interruptor" style="justify-content:flex-start;margin-top:.5rem"><input type="checkbox" name="activo" [ngModel]="f().activo" (ngModelChange)="campo('activo', $event)" /><span>Activo</span></label>
          @if (error()) { <div class="aviso-banda error pequeno" role="alert"><app-icono nombre="circle-alert" /><div>{{ error() }}</div></div> }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="ocupado()"><app-icono nombre="save" [tam]="16" />Guardar</button></div>
      </form>
    </dialog>
  `,
})
export class Buzones implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly catalogos = inject(CatalogosService);
  private readonly fuentes = inject(FuentesService);
  protected readonly personas = this.fuentes.personas();
  protected readonly series = this.fuentes.seriesDocumentales();
  protected readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly buzones = signal<Buzon[]>([]);
  protected readonly niveles = signal<{ codigo: string; nombre: string }[]>([]);
  protected readonly f = signal<Formulario>({ ...VACIO });
  protected readonly editando = signal<string | null>(null);
  protected readonly ocupado = signal(false);
  protected readonly error = signal('');

  ngOnInit(): void {
    void this.cargar();
    void this.catalogos.lista('nivel_acceso').then((l) => this.niveles.set(l)).catch(() => undefined);
  }

  private async cargar(): Promise<void> {
    try { this.buzones.set(await firstValueFrom(this.http.get<Buzon[]>('/api/buzones'))); } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected campo<K extends keyof Formulario>(k: K, v: Formulario[K]): void { this.f.update((x) => ({ ...x, [k]: v })); }

  protected nuevo(): void {
    this.editando.set(null); this.error.set(''); this.f.set({ ...VACIO });
    this.dlg()?.nativeElement.showModal();
  }

  protected editar(b: Buzon): void {
    this.editando.set(b.id); this.error.set('');
    this.f.set({ nombre: b.nombre, servidor: b.servidor, puerto: b.puerto, ssl: b.ssl, usuario: b.usuario, contrasena: '', carpeta: b.carpeta, carpetaCapturados: b.carpetaCapturados ?? '',
      responsableId: b.responsableId, nivelAcceso: b.nivelAcceso, serie: b.serie, tipoDocumental: b.tipoDocumental ?? '', archivarPorNumero: b.archivarPorNumero,
      remitentes: b.remitentes ?? '', activo: b.activo });
    this.dlg()?.nativeElement.showModal();
  }

  protected async guardar(): Promise<void> {
    const x = this.f();
    if (!x.nombre.trim() || !x.servidor.trim() || !x.usuario.trim() || !x.responsableId || !x.serie) { this.error.set('Complete los campos obligatorios.'); return; }
    const cuerpo = { ...x, ssl: x.puerto !== 143, contrasena: x.contrasena || null, tipoDocumental: x.tipoDocumental || null, remitentes: x.remitentes.trim() || null };
    this.ocupado.set(true); this.error.set('');
    try {
      const id = this.editando();
      await firstValueFrom(id ? this.http.put(`/api/buzones/${id}`, cuerpo) : this.http.post('/api/buzones', cuerpo));
      this.dlg()?.nativeElement.close();
      this.avisos.ok('Buzón guardado. Pulse «Revisar ahora» para probarlo.');
      await this.cargar();
    } catch (e) { this.error.set(mensajeError(e)); } finally { this.ocupado.set(false); }
  }

  protected async revisar(b: Buzon): Promise<void> {
    this.ocupado.set(true);
    try {
      const r = await firstValueFrom(this.http.post<{ capturados: number }>(`/api/buzones/${b.id}/revisar`, {}));
      this.avisos.ok(r.capturados ? `Se capturaron ${r.capturados} correo(s).` : 'Conexión correcta: no hay correos nuevos.');
    } catch { /* el error queda en la fila del buzón; el aviso general ya lo mostró */ } finally { this.ocupado.set(false); await this.cargar(); }
  }

  protected async quitar(b: Buzon): Promise<void> {
    if (!await preguntar(`¿Quitar el buzón «${b.nombre}»? Lo ya capturado se conserva.`)) return;
    try { await firstValueFrom(this.http.delete(`/api/buzones/${b.id}`)); await this.cargar(); } catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
