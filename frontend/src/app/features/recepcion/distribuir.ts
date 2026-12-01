import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { Destinatario, TipoDistribucion } from '@core/archivo';
import { ConfiguracionService } from '@core/configuracion.service';
import { mensajeError } from '@core/interceptor';
import { Unidad } from '@core/modelos';
import { Icono } from '@shared/icono';

export interface FilaDestino { unidadId: string; usuarioId: string; tipo: TipoDistribucion; instruccion: string; fechaLimite: string; }

/** Fecha local (yyyy-MM-dd) a N días de hoy, para la fecha límite sugerida. */
export function fechaEnDias(dias: number): string {
  const d = new Date();
  d.setDate(d.getDate() + dias);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/**
 * Editor de destinos de una distribución (unidad, persona opcional, trámite o copia, instrucción y fecha límite).
 * Lo usan la recepción de correspondencia y la ficha del documento.
 */
@Component({
  selector: 'app-destinos',
  imports: [FormsModule, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="destinos">
      @for (d of filas(); track $index; let i = $index) {
        <div class="destino">
          <label class="campo"><span>Unidad <em>*</em></span>
            <select [name]="'u' + i" [ngModel]="d.unidadId" (ngModelChange)="cambiar(i, 'unidadId', $event); cambiar(i, 'usuarioId', '')">
              <option value="">Elija…</option>
              @for (u of unidades(); track u.id) { <option [value]="u.id">{{ u.nombre }}</option> }</select></label>
          <label class="campo"><span>Persona</span>
            <select [name]="'p' + i" [ngModel]="d.usuarioId" (ngModelChange)="cambiar(i, 'usuarioId', $event)" [disabled]="!d.unidadId">
              <option value="">Toda la unidad</option>
              @for (p of personasDe(d.unidadId); track p.id) { <option [value]="p.id">{{ p.nombre }}</option> }</select></label>
          <label class="campo"><span>Para</span>
            <select [name]="'t' + i" [ngModel]="d.tipo" (ngModelChange)="cambiar(i, 'tipo', $event)">
              <option value="Tramite">Trámite</option><option value="Copia">Copia informativa</option></select></label>
          <label class="campo"><span>Fecha límite</span>
            <input [name]="'f' + i" type="date" [ngModel]="d.fechaLimite" (ngModelChange)="cambiar(i, 'fechaLimite', $event)" [disabled]="d.tipo === 'Copia'" /></label>
          <button class="btn fantasma chico" type="button" (click)="quitar(i)" [disabled]="filas().length === 1" [attr.aria-label]="'Quitar el destino ' + (i + 1)"><app-icono nombre="trash-2" [tam]="15" /></button>
          <label class="campo ancho"><span class="sr">Instrucción</span>
            <input [name]="'i' + i" maxlength="1000" placeholder="Instrucción (opcional): qué se espera de quien lo recibe" [ngModel]="d.instruccion" (ngModelChange)="cambiar(i, 'instruccion', $event)" /></label>
        </div>
      }
      <button class="btn sec chico" type="button" (click)="agregar()" style="justify-self:start"><app-icono nombre="plus" [tam]="14" />Otro destino</button>
    </div>
  `,
})
export class Destinos {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ConfiguracionService);
  protected readonly unidades = signal<Unidad[]>([]);
  private readonly personas = signal<Destinatario[]>([]);
  readonly filas = signal<FilaDestino[]>([]);

  constructor() {
    this.reiniciar();
    void firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).then((u) => this.unidades.set(u.filter((x) => x.activa)));
    void firstValueFrom(this.http.get<Destinatario[]>('/api/recepcion/destinatarios')).then((p) => this.personas.set(p)).catch(() => undefined);
  }

  private nueva(): FilaDestino {
    return { unidadId: '', usuarioId: '', tipo: 'Tramite', instruccion: '', fechaLimite: fechaEnDias(Number(this.config.parametro('archivo.distribucion_dias_atencion') ?? 5)) };
  }

  reiniciar(): void {
    this.filas.set([this.nueva()]);
  }

  protected personasDe(unidadId: string): Destinatario[] {
    return this.personas().filter((p) => p.unidadId === unidadId);
  }

  protected cambiar<K extends keyof FilaDestino>(i: number, k: K, v: FilaDestino[K]): void {
    this.filas.update((l) => l.map((f, j) => (j === i ? { ...f, [k]: v } : f)));
  }

  protected agregar(): void {
    this.filas.update((l) => [...l, this.nueva()]);
  }

  protected quitar(i: number): void {
    this.filas.update((l) => l.filter((_, j) => j !== i));
  }

  /** Destinos completos listos para la API (las filas sin unidad se ignoran). */
  destinos(): object[] {
    return this.filas().filter((f) => f.unidadId).map((f) => ({
      unidadId: f.unidadId, usuarioId: f.usuarioId || null, tipo: f.tipo, instruccion: f.instruccion.trim() || null,
      fechaLimite: f.tipo === 'Tramite' && f.fechaLimite ? f.fechaLimite : null,
    }));
  }
}

/** Diálogo para distribuir un documento ya registrado. */
@Component({
  selector: 'app-distribuir',
  imports: [Destinos, Icono],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <dialog #dlg aria-labelledby="tit-dist" style="max-width:880px">
      <div class="dlg-cab"><div><h2 id="tit-dist">Distribuir {{ codigo() }}</h2>
        <p>Quien lo recibe podrá consultarlo aunque sea confidencial; los restringidos siguen exigiendo su permiso.</p></div>
        <button class="cerrar" type="button" (click)="dlg.close()" aria-label="Cerrar"><app-icono nombre="x" /></button></div>
      <div class="dlg-cuerpo">
        <app-destinos #dest />
        @if (error()) { <div class="aviso-banda error pequeno" role="alert" style="margin-top:.8rem"><app-icono nombre="circle-alert" /><div style="white-space:pre-line">{{ error() }}</div></div> }
      </div>
      <div class="dlg-pie"><button class="btn sec" type="button" (click)="dlg.close()">Cancelar</button>
        <button class="btn" type="button" (click)="enviar()" [disabled]="enviando() || !hayDestinos()"><app-icono nombre="send" [tam]="16" />Distribuir</button></div>
    </dialog>
  `,
})
export class Distribuir {
  private readonly http = inject(HttpClient);
  readonly distribuido = output<number>();
  protected readonly dlg = viewChild.required<ElementRef<HTMLDialogElement>>('dlg');
  protected readonly dest = viewChild.required<Destinos>('dest');
  protected readonly codigo = signal('');
  protected readonly error = signal('');
  protected readonly enviando = signal(false);
  private documentoId = '';
  protected readonly hayDestinos = computed(() => this.dest().filas().some((f) => f.unidadId));

  abrir(documentoId: string, codigo: string): void {
    this.documentoId = documentoId;
    this.codigo.set(codigo);
    this.error.set('');
    this.dest().reiniciar();
    this.dlg().nativeElement.showModal();
  }

  protected async enviar(): Promise<void> {
    this.enviando.set(true);
    this.error.set('');
    try {
      const r = await firstValueFrom(this.http.post<{ distribuidas: number }>(`/api/documentos/${this.documentoId}/distribuciones`, { destinos: this.dest().destinos() }));
      this.dlg().nativeElement.close();
      this.distribuido.emit(r.distribuidas);
    } catch (e) {
      const lista = (e as { error?: { errors?: Record<string, string[]> } })?.error?.errors;
      this.error.set(lista ? Object.values(lista).flat().join('\n') : mensajeError(e));
    } finally {
      this.enviando.set(false);
    }
  }
}
