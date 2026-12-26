import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { erroresCampo, mensajeError } from '@core/interceptor';
import { NotificacionesService } from '@core/notificaciones.service';
import { SesionService } from '@core/sesion.service';
import { FechaPipe } from '@shared/comunes';
import { Icono } from '@shared/icono';
import { Selector } from '@shared/selector';
import { Organo, Sesion, Tema, fuenteDocumentos, fuentePersonas } from './modelo';

import { hoyLocal } from '@core/hoy';
interface Miembro { id: string; usuarioId: string; nombre: string; nombreUsuario: string; rol: 'Secretaria' | 'Presidencia' | 'Miembro' | 'Auditoria'; cargo: string | null; sinVoto: boolean; orden: number }
interface Unidad { id: string; codigo: string; nombre: string; activa: boolean }

const ROLES: { v: Miembro['rol']; t: string }[] = [
  { v: 'Secretaria', t: 'Secretaría' }, { v: 'Presidencia', t: 'Presidencia' }, { v: 'Miembro', t: 'Miembro' }, { v: 'Auditoria', t: 'Auditoría (solo lectura)' },
];

type Dialogo = 'organo' | 'miembro' | 'sesion' | 'acta' | 'asociar' | 'tema';

/** Órganos colegiados, sus miembros y roles, sus sesiones (con la aprobación del acta, que da firmeza) y el catálogo de temas. */
@Component({
  selector: 'app-organos',
  imports: [FormsModule, RouterLink, Icono, FechaPipe, Selector],
  changeDetection: ChangeDetectionStrategy.OnPush,
  styles: `
    .og-cuerpo { display: grid; grid-template-columns: minmax(0, 18rem) minmax(0, 1fr); gap: 1rem; align-items: start; }
    @media (max-width: 860px) { .og-cuerpo { grid-template-columns: minmax(0, 1fr); } }
    .og-lista { list-style: none; margin: 0; padding: 0; }
    .og-lista button { display: block; width: 100%; text-align: left; font: inherit; background: none; border: 1px solid transparent; border-radius: 8px; padding: .55rem .7rem; cursor: pointer; color: inherit; }
    .og-lista button[aria-current="true"] { background: var(--sup-2, #eef2f8); border-color: var(--borde, #e2e7f0); }
    .og-lista small { color: var(--texto-tenue, #64748b); }
    .lista-sim { list-style: none; margin: 0; padding: 0; }
    .lista-sim li { display: flex; gap: .5rem; align-items: center; justify-content: space-between; padding: .45rem 0; border-top: 1px solid var(--borde, #e2e7f0); flex-wrap: wrap; }
    .lista-sim li > div { min-width: 0; overflow-wrap: anywhere; }
  `,
  template: `
    <div class="pagina-cab">
      <div><div class="ceja"><a routerLink="/acuerdos">Control de acuerdos</a></div><h1>Órganos colegiados</h1>
        <p>Cada órgano numera sus acuerdos con su código. Quien es Secretaría registra sesiones y acuerdos, aprueba actas y valida el cumplimiento.</p></div>
      @if (admin) { <div class="fila-btn"><button class="btn" type="button" (click)="abrirOrgano(null)"><app-icono nombre="plus" [tam]="16" />Nuevo órgano</button></div> }
    </div>
    <div class="og-cuerpo">
      <section class="tarjeta">
        <ul class="og-lista">
          @for (o of organos(); track o.id) {
            <li><button type="button" [attr.aria-current]="sel()?.id === o.id" (click)="elegir(o)">
              <b>{{ o.codigo }}</b> · {{ o.nombre }}<br /><small>{{ o.miembros }} miembros{{ o.soySecretaria ? ' · usted es Secretaría' : '' }}{{ o.activo ? '' : ' · inactivo' }}</small></button></li>
          } @empty { <li class="tenue">No hay órganos registrados.</li> }
        </ul>
        @if (admin) {
          <hr />
          <div class="tarjeta-cab"><h2>Temas</h2><button class="btn sec chico" type="button" (click)="abrir('tema')"><app-icono nombre="plus" [tam]="14" />Tema</button></div>
          <ul class="lista-sim">@for (t of temas(); track t.id) { <li><span>{{ t.nombre }}{{ t.activo ? '' : ' (inactivo)' }}</span></li> }</ul>
        }
      </section>

      @if (sel(); as o) {
        <div>
          <section class="tarjeta">
            <div class="tarjeta-cab"><div><h2>{{ o.nombre }}</h2>
              <p>Código {{ o.codigo }} · plazo por defecto {{ o.plazoDiasDefecto }} días hábiles · {{ o.diasEscalamiento ? 'escala a la jefatura a los ' + o.diasEscalamiento + ' días de atraso' : 'sin escalamiento' }}
                {{ o.unidadSecretaria ? ' · secretaría en ' + o.unidadSecretaria : '' }}
                @if (o.firmezaAlFirmarActa) { · el acta se aprueba al firmarla la Presidencia y la Secretaría }
                @if (o.publicarEnPortal) { · publica sus acuerdos públicos en el portal }
                · {{ o.integrantes ? o.integrantes + ' integrantes con voto' : 'integrantes: los miembros con voto' }} · actas con {{ o.modalidadActa === 'ResumenFiel' ? 'resumen fiel' : 'transcripción literal' }}{{ o.firmaSecretariaEnActa ? ' · firma la Secretaría' : '' }}</p></div>
              @if (admin) { <button class="btn sec chico" type="button" (click)="abrirOrgano(o)"><app-icono nombre="pencil" [tam]="14" />Editar</button> }</div>
          </section>

          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><h2>Sesiones</h2>
              <div class="fila-btn"><a class="btn sec chico" routerLink="/acuerdos/sesiones"><app-icono nombre="gavel" [tam]="14" />Sesiones y actas</a>
              @if (o.soySecretaria || admin) { <button class="btn sec chico" type="button" (click)="abrir('sesion')"><app-icono nombre="plus" [tam]="14" />Registrar sesión anterior</button> }</div></div>
            <div class="tabla-envoltura"><table class="tabla">
              <thead><tr><th>Sesión</th><th>Fecha</th><th>Acuerdos</th><th>Acta</th><th></th></tr></thead>
              <tbody>
                @for (s of sesiones(); track s.id) {
                  <tr><td><a [routerLink]="['/acuerdos/sesiones', s.id]">{{ s.numero }}</a><small class="tenue"> · {{ s.tipo === 'Ordinaria' ? 'ordinaria' : 'extraordinaria' }}</small></td>
                    <td>{{ s.fecha | fecha: false }}</td>
                    <td>{{ s.acuerdos }}{{ s.pendientesFirmeza ? ' (' + s.pendientesFirmeza + ' pendientes de firmeza)' : '' }}</td>
                    <td>@if (s.actaAprobada) { Aprobada{{ s.aprobadaEn ? ' en la sesión ' + s.aprobadaEn : '' }} } @else { Sin aprobar }
                      @if (s.actaDocumentoId) { · <a [routerLink]="['/documentos', s.actaDocumentoId]">ver</a> }</td>
                    <td>@if (!s.actaAprobada && (o.soySecretaria || admin)) {
                      <div class="fila-btn">
                        @if (o.firmezaAlFirmarActa) {
                          <button class="btn sec chico" type="button" (click)="abrirAsociar(s)"><app-icono nombre="paperclip" [tam]="14" />{{ s.actaDocumentoId ? 'Cambiar acta' : 'Asociar acta' }}</button> }
                        <button class="btn sec chico" type="button" (click)="abrirActa(s)"><app-icono nombre="stamp" [tam]="14" />Aprobar acta</button></div> }</td></tr>
                } @empty { <tr><td colspan="5" class="tenue">Sin sesiones.</td></tr> }
              </tbody>
            </table></div>
          </section>

          <section class="tarjeta" style="margin-top:1rem">
            <div class="tarjeta-cab"><h2>Miembros</h2>
              @if (admin) { <button class="btn sec chico" type="button" (click)="abrir('miembro')"><app-icono nombre="user-plus" [tam]="14" />Miembro</button> }</div>
            <ul class="lista-sim">
              @for (m of miembros(); track m.id) {
                <li><div><b>{{ m.nombre }}</b><small class="tenue"> · {{ rol(m.rol) }}{{ m.cargo ? ' · ' + m.cargo : '' }}{{ m.sinVoto ? ' · sin voto' : '' }}</small></div>
                  @if (admin) { <button class="btn fantasma chico" type="button" (click)="editarMiembro(m)" [attr.aria-label]="'Editar a ' + m.nombre"><app-icono nombre="pencil" [tam]="14" /></button>
                    <button class="btn fantasma chico" type="button" (click)="quitarMiembro(m)" [attr.aria-label]="'Quitar a ' + m.nombre"><app-icono nombre="x" [tam]="14" /></button> }</li>
              } @empty { <li class="tenue">Sin miembros.</li> }
            </ul>
          </section>
        </div>
      }
    </div>

    <dialog #dlg aria-labelledby="tit-og" style="width:min(36rem, 96vw)">
      <form (submit)="$event.preventDefault(); guardar()" novalidate>
        <div class="dlg-cab"><div><h2 id="tit-og">{{ titulos[dialogo()] }}</h2></div>
          <button class="cerrar" type="button" (click)="cerrar()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
        <div class="dlg-cuerpo">
          @switch (dialogo()) {
            @case ('organo') {
              <div class="rejilla r-2">
                <label class="campo"><span>Código</span><input name="cod" maxlength="12" [ngModel]="oCodigo()" (ngModelChange)="oCodigo.set($event)" placeholder="JD, CM…" />
                  @if (err()['codigo']; as e) { <small class="error-campo">{{ e }}</small> } @else { <small class="ayuda">Encabeza el número de cada acuerdo.</small> }</label>
                <label class="campo"><span>Nombre</span><input name="nom" maxlength="200" [ngModel]="oNombre()" (ngModelChange)="oNombre.set($event)" />
                  @if (err()['nombre']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              </div>
              <label class="campo"><span>Descripción</span><input name="des" maxlength="1000" [ngModel]="oDescripcion()" (ngModelChange)="oDescripcion.set($event)" /></label>
              <div class="rejilla r-2">
                <label class="campo"><span>Unidad de la Secretaría</span><select name="uni" [ngModel]="oUnidad()" (ngModelChange)="oUnidad.set($event)">
                  <option value="">Ninguna</option>@for (u of unidades(); track u.id) { <option [value]="u.id">{{ u.nombre }}</option> }</select></label>
                <label class="campo"><span>Serie del expediente</span><input name="serie" maxlength="60" [ngModel]="oSerie()" (ngModelChange)="oSerie.set($event)" placeholder="Código de la serie (opcional)" /></label>
                <label class="campo"><span>Plazo por defecto (días hábiles)</span><input type="number" min="1" max="365" name="plazo" [ngModel]="oPlazo()" (ngModelChange)="oPlazo.set($event)" /></label>
                <label class="campo"><span>Escalar tras (días de atraso, 0 = no)</span><input type="number" min="0" max="90" name="esc" [ngModel]="oEscala()" (ngModelChange)="oEscala.set($event)" /></label>
              </div>
              <label class="casilla"><input type="checkbox" name="fir" [ngModel]="oFirmeza()" (ngModelChange)="oFirmeza.set($event)" />El acta queda aprobada al firmarla digitalmente la Presidencia y la Secretaría</label>
              <label class="casilla"><input type="checkbox" name="pub" [ngModel]="oPortal()" (ngModelChange)="oPortal.set($event)" />Publicar en el portal de transparencia sus acuerdos de acceso público</label>
              <div class="rejilla r-2">
                <label class="campo"><span>Integrantes con voto (según su ley)</span><input type="number" min="0" max="99" name="int" [ngModel]="oIntegrantes()" (ngModelChange)="oIntegrantes.set($event)" />
                  <small class="ayuda">Base del quórum y de los dos tercios. 0: se cuentan los miembros con voto registrados.</small></label>
                <label class="campo"><span>Redacción de las intervenciones</span><select name="mact" [ngModel]="oModalidadActa()" (ngModelChange)="oModalidadActa.set($event)">
                  <option value="TranscripcionLiteral">Transcripción literal (art. 56.2 LGAP)</option><option value="ResumenFiel">Resumen fiel</option></select></label>
              </div>
              <label class="casilla"><input type="checkbox" name="fsec" [ngModel]="oFirmaSecretaria()" (ngModelChange)="oFirmaSecretaria.set($event)" />La Secretaría también firma las actas (además de la Presidencia y los disidentes)</label>
              <label class="casilla"><input type="checkbox" name="act" [ngModel]="oActivo()" (ngModelChange)="oActivo.set($event)" />Activo</label>
            }
            @case ('miembro') {
              <div class="campo"><span>Persona</span><app-selector name="per" [fuente]="personas" placeholder="Busque a la persona" [ngModel]="persona()" (ngModelChange)="persona.set($event)" />
                @if (err()['usuarioId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
              <label class="campo"><span>Rol en el órgano</span><select name="rol" [ngModel]="rolSel()" (ngModelChange)="rolSel.set($event)">
                @for (r of roles; track r.v) { <option [value]="r.v">{{ r.t }}</option> }</select>
                <small class="ayuda">La Secretaría también necesita el rol «Secretaría de órganos colegiados» en Roles.</small></label>
              <div class="rejilla r-2">
                <label class="campo"><span>Cargo en el acta</span><input name="cargo" maxlength="80" [ngModel]="mCargo()" (ngModelChange)="mCargo.set($event)" placeholder="Presidente, Vicepresidenta, Director, Fiscal…" /></label>
                <label class="campo"><span>Orden jerárquico</span><input type="number" min="0" max="99" name="ord" [ngModel]="mOrden()" (ngModelChange)="mOrden.set($event)" /></label>
              </div>
              <label class="casilla"><input type="checkbox" name="sv" [ngModel]="mSinVoto()" (ngModelChange)="mSinVoto.set($event)" />Con voz pero sin voto (fiscal, secretaría de actas, representante ejecutivo: art. 54.2 LGAP)</label>
            }
            @case ('sesion') {
              <div class="rejilla r-3">
                <label class="campo"><span>Número</span><input name="num" maxlength="20" [ngModel]="sNumero()" (ngModelChange)="sNumero.set($event)" placeholder="43-2026" />
                  @if (err()['numero']; as e) { <small class="error-campo">{{ e }}</small> }</label>
                <label class="campo"><span>Tipo</span><select name="tipo" [ngModel]="sTipo()" (ngModelChange)="sTipo.set($event)">
                  <option value="Ordinaria">Ordinaria</option><option value="Extraordinaria">Extraordinaria</option></select></label>
                <label class="campo"><span>Fecha</span><input type="date" name="fecha" [ngModel]="sFecha()" (ngModelChange)="sFecha.set($event)" /></label>
              </div>
              <div class="campo"><span>Acta (opcional)</span><app-selector name="acta" [fuente]="documentos" placeholder="Documento del acta" [ngModel]="documento()" (ngModelChange)="documento.set($event)" /></div>
            }
            @case ('acta') {
              <p>Al aprobar el acta de la sesión <b>{{ sesionActa()?.numero }}</b>, sus acuerdos ordinarios quedan en firme y los que tienen responsable se comunican de inmediato.</p>
              <label class="campo"><span>Aprobada en la sesión</span><select name="en" [ngModel]="aprobadaEn()" (ngModelChange)="aprobadaEn.set($event)">
                <option value="">Sin indicar</option>
                @for (s of posteriores(); track s.id) { <option [value]="s.id">{{ s.numero }}</option> }</select>
                @if (err()['aprobadaEnSesionId']; as e) { <small class="error-campo">{{ e }}</small> }</label>
              <div class="campo"><span>Acta aprobada (opcional)</span><app-selector name="acta" [fuente]="documentos" placeholder="Documento del acta" [ngModel]="documento()" (ngModelChange)="documento.set($event)" /></div>
            }
            @case ('asociar') {
              <p>Asocie el documento del acta de la sesión <b>{{ sesionActa()?.numero }}</b>. Cuando lo firmen digitalmente la Presidencia y la Secretaría del órgano,
                el acta queda aprobada sola: sus acuerdos pasan a en firme y los que tienen responsable se comunican.</p>
              <div class="campo"><span>Documento del acta</span><app-selector name="acta" [fuente]="documentos" placeholder="Busque el acta por código o título" [ngModel]="documento()" (ngModelChange)="documento.set($event)" />
                @if (err()['actaDocumentoId']; as e) { <small class="error-campo">{{ e }}</small> }</div>
            }
            @case ('tema') {
              <label class="campo"><span>Nombre</span><input name="tema" maxlength="100" [ngModel]="tNombre()" (ngModelChange)="tNombre.set($event)" />
                @if (err()['nombre']; as e) { <small class="error-campo">{{ e }}</small> }</label>
            }
          }
        </div>
        <div class="dlg-pie"><button class="btn sec" type="button" (click)="cerrar()">Cancelar</button>
          <button class="btn" type="submit" [disabled]="enviando()">{{ dialogo() === 'acta' ? 'Aprobar acta' : dialogo() === 'asociar' ? 'Asociar' : 'Guardar' }}</button></div>
      </form>
    </dialog>
  `,
})
export class Organos {
  private readonly http = inject(HttpClient);
  private readonly avisos = inject(NotificacionesService);
  private readonly dlg = viewChild<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly admin = inject(SesionService).tiene('acuerdos.administrar');

  protected readonly roles = ROLES;
  protected readonly titulos: Record<Dialogo, string> = { organo: 'Órgano colegiado', miembro: 'Agregar miembro', sesion: 'Nueva sesión', acta: 'Aprobar acta', asociar: 'Asociar el acta', tema: 'Nuevo tema' };
  protected readonly personas = fuentePersonas(this.http);
  protected readonly documentos = fuenteDocumentos(this.http);
  protected readonly organos = signal<Organo[]>([]);
  protected readonly sel = signal<Organo | null>(null);
  protected readonly sesiones = signal<Sesion[]>([]);
  protected readonly miembros = signal<Miembro[]>([]);
  protected readonly temas = signal<Tema[]>([]);
  protected readonly unidades = signal<Unidad[]>([]);
  protected readonly dialogo = signal<Dialogo>('organo');
  protected readonly err = signal<Record<string, string>>({});
  protected readonly enviando = signal(false);

  protected readonly editando = signal<string | null>(null);
  protected readonly oCodigo = signal(''); protected readonly oNombre = signal(''); protected readonly oDescripcion = signal('');
  protected readonly oUnidad = signal(''); protected readonly oSerie = signal(''); protected readonly oPlazo = signal(10); protected readonly oEscala = signal(5);
  protected readonly oActivo = signal(true); protected readonly oFirmeza = signal(false); protected readonly oPortal = signal(false);
  protected readonly persona = signal<string | null>(null); protected readonly rolSel = signal<Miembro['rol']>('Miembro');
  protected readonly mCargo = signal(''); protected readonly mSinVoto = signal(false); protected readonly mOrden = signal(0);
  protected readonly oIntegrantes = signal(0); protected readonly oModalidadActa = signal<'TranscripcionLiteral' | 'ResumenFiel'>('TranscripcionLiteral');
  protected readonly oFirmaSecretaria = signal(true);
  protected readonly sNumero = signal(''); protected readonly sTipo = signal('Ordinaria'); protected readonly sFecha = signal(hoyLocal());
  protected readonly documento = signal<string | null>(null);
  protected readonly sesionActa = signal<Sesion | null>(null); protected readonly aprobadaEn = signal('');
  protected readonly tNombre = signal('');

  protected readonly posteriores = computed(() => {
    const s = this.sesionActa();
    return s ? this.sesiones().filter((x) => x.id !== s.id && x.fecha >= s.fecha) : [];
  });

  constructor() { void this.cargar(); }

  protected rol = (r: Miembro['rol']) => ROLES.find((x) => x.v === r)?.t ?? r;

  private async cargar(): Promise<void> {
    try {
      this.organos.set(await firstValueFrom(this.http.get<Organo[]>('/api/acuerdos/organos')));
      if (this.admin) {
        this.temas.set(await firstValueFrom(this.http.get<Tema[]>('/api/acuerdos/temas')));
        this.unidades.set((await firstValueFrom(this.http.get<Unidad[]>('/api/unidades'))).filter((u) => u.activa));
      }
      const actual = this.organos().find((o) => o.id === this.sel()?.id) ?? this.organos().find((o) => o.soySecretaria) ?? this.organos()[0];
      if (actual) await this.elegir(actual);
    } catch (e) { this.avisos.error(mensajeError(e)); }
  }

  protected async elegir(o: Organo): Promise<void> {
    this.sel.set(o);
    const [s, m] = await Promise.all([
      firstValueFrom(this.http.get<Sesion[]>(`/api/acuerdos/organos/${o.id}/sesiones`)), firstValueFrom(this.http.get<Miembro[]>(`/api/acuerdos/organos/${o.id}/miembros`)),
    ]);
    this.sesiones.set(s); this.miembros.set(m);
  }

  protected abrir(d: Dialogo): void {
    this.dialogo.set(d); this.err.set({}); this.persona.set(null); this.documento.set(null); this.tNombre.set(''); this.sNumero.set('');
    this.rolSel.set('Miembro'); this.mCargo.set(''); this.mSinVoto.set(false); this.mOrden.set(this.miembros().length + 1);
    this.dlg()?.nativeElement.showModal();
  }

  protected abrirOrgano(o: Organo | null): void {
    this.editando.set(o?.id ?? null);
    this.oCodigo.set(o?.codigo ?? ''); this.oNombre.set(o?.nombre ?? ''); this.oDescripcion.set(o?.descripcion ?? ''); this.oUnidad.set(o?.unidadSecretariaId ?? '');
    this.oSerie.set(o?.serie ?? ''); this.oPlazo.set(o?.plazoDiasDefecto ?? 10); this.oEscala.set(o?.diasEscalamiento ?? 5); this.oActivo.set(o?.activo ?? true);
    this.oFirmeza.set(o?.firmezaAlFirmarActa ?? false); this.oPortal.set(o?.publicarEnPortal ?? false);
    this.oIntegrantes.set(o?.integrantes ?? 0); this.oModalidadActa.set(o?.modalidadActa ?? 'TranscripcionLiteral'); this.oFirmaSecretaria.set(o?.firmaSecretariaEnActa ?? true);
    this.abrir('organo');
  }

  protected editarMiembro(m: Miembro): void {
    this.abrir('miembro');
    this.persona.set(m.usuarioId); this.rolSel.set(m.rol); this.mCargo.set(m.cargo ?? ''); this.mSinVoto.set(m.sinVoto); this.mOrden.set(m.orden);
  }

  protected abrirActa(s: Sesion): void { this.sesionActa.set(s); this.aprobadaEn.set(''); this.abrir('acta'); }

  protected abrirAsociar(s: Sesion): void { this.sesionActa.set(s); this.abrir('asociar'); this.documento.set(s.actaDocumentoId); }

  protected cerrar(): void { this.dlg()?.nativeElement.close(); }

  protected async guardar(): Promise<void> {
    const o = this.sel();
    this.enviando.set(true);
    this.err.set({});
    try {
      switch (this.dialogo()) {
        case 'organo': {
          const cuerpo = { codigo: this.oCodigo().trim(), nombre: this.oNombre().trim(), descripcion: this.oDescripcion().trim() || null, unidadSecretariaId: this.oUnidad() || null,
            plazoDiasDefecto: +this.oPlazo(), diasEscalamiento: +this.oEscala(), serie: this.oSerie().trim() || null, activo: this.oActivo(),
            firmezaAlFirmarActa: this.oFirmeza(), publicarEnPortal: this.oPortal(), integrantes: +this.oIntegrantes(), modalidadActa: this.oModalidadActa(),
            firmaSecretariaEnActa: this.oFirmaSecretaria() };
          if (this.editando()) await firstValueFrom(this.http.put(`/api/acuerdos/organos/${this.editando()}`, cuerpo));
          else await firstValueFrom(this.http.post('/api/acuerdos/organos', cuerpo));
          break;
        }
        case 'miembro': await firstValueFrom(this.http.post(`/api/acuerdos/organos/${o!.id}/miembros`, {
          usuarioId: this.persona(), rol: this.rolSel(), cargo: this.mCargo().trim() || null, sinVoto: this.mSinVoto(), orden: +this.mOrden() })); break;
        case 'sesion': await firstValueFrom(this.http.post(`/api/acuerdos/organos/${o!.id}/sesiones`, { numero: this.sNumero().trim(), tipo: this.sTipo(), fecha: this.sFecha(), actaDocumentoId: this.documento() })); break;
        case 'acta': {
          const r = await firstValueFrom(this.http.post<{ firmes: number; comunicados: number }>(`/api/acuerdos/sesiones/${this.sesionActa()!.id}/aprobar-acta`,
            { aprobadaEnSesionId: this.aprobadaEn() || null, actaDocumentoId: this.documento() }));
          this.avisos.ok(`Acta aprobada: ${r.firmes} acuerdo(s) en firme, ${r.comunicados} comunicado(s).`);
          break;
        }
        case 'asociar': {
          if (!this.documento()) { this.err.set({ actaDocumentoId: 'Elija el documento del acta.' }); return; }
          const r = await firstValueFrom(this.http.put<{ aprobada: boolean }>(`/api/acuerdos/sesiones/${this.sesionActa()!.id}/acta`, { actaDocumentoId: this.documento() }));
          if (r.aprobada) this.avisos.ok('El acta ya estaba firmada por la Presidencia y la Secretaría: quedó aprobada y sus acuerdos en firme.');
          else this.avisos.ok('Acta asociada. Quedará aprobada cuando la firmen la Presidencia y la Secretaría.');
          break;
        }
        case 'tema': await firstValueFrom(this.http.post('/api/acuerdos/temas', { nombre: this.tNombre().trim(), activo: true })); break;
      }
      if (this.dialogo() !== 'acta' && this.dialogo() !== 'asociar') this.avisos.ok('Guardado.');
      this.cerrar();
      await this.cargar();
    } catch (e) {
      const c = erroresCampo(e);
      if (Object.keys(c).length) this.err.set(c); else this.avisos.error(mensajeError(e));
    } finally { this.enviando.set(false); }
  }

  protected async quitarMiembro(m: Miembro): Promise<void> {
    try { await firstValueFrom(this.http.delete(`/api/acuerdos/organos/${this.sel()!.id}/miembros/${m.usuarioId}`)); await this.elegir(this.sel()!); }
    catch (e) { this.avisos.error(mensajeError(e)); }
  }
}
