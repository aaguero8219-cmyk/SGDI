import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

interface DiaNoHabil { fecha: string; anual: boolean; }

/** AAAA-MM-DD de una fecha local. */
function iso(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
}

/** ¿Es hábil? Sin sábados, domingos ni días no hábiles (los anuales se repiten cada año en el mismo día y mes). */
export function esHabil(fecha: string, noHabiles: readonly DiaNoHabil[]): boolean {
  const [a, m, d] = fecha.split('-').map(Number);
  const dia = new Date(a!, m! - 1, d!).getDay();
  if (dia === 0 || dia === 6) return false;
  return !noHabiles.some((f) => (f.anual ? f.fecha.slice(5) === fecha.slice(5) : f.fecha === fecha));
}

/** Fecha a <dias> días de <desde>: hábiles (contados desde el día siguiente) o naturales. */
export function sumarDias(dias: number, habiles: boolean, noHabiles: readonly DiaNoHabil[], desde = new Date()): string {
  const d = new Date(desde.getFullYear(), desde.getMonth(), desde.getDate());
  if (!habiles) { d.setDate(d.getDate() + dias); return iso(d); }
  for (let n = 0; n < dias;) { d.setDate(d.getDate() + 1); if (esHabil(iso(d), noHabiles)) n++; }
  return iso(d);
}

/**
 * Calendario de los plazos de la bandeja: si la organización los cuenta en días hábiles y cuáles días no lo son.
 * Se carga una vez; mientras tanto se cuenta en días naturales.
 */
@Injectable({ providedIn: 'root' })
export class CalendarioService {
  private readonly http = inject(HttpClient);
  readonly habiles = signal(false);
  private readonly noHabiles = signal<DiaNoHabil[]>([]);
  private cargado?: Promise<void>;

  cargar(): Promise<void> {
    return (this.cargado ??= firstValueFrom(this.http.get<{ habiles: boolean; feriados: DiaNoHabil[] }>('/api/feriados/bandeja'))
      .then((r) => { this.habiles.set(r.habiles); this.noHabiles.set(r.feriados); })
      .catch(() => { this.cargado = undefined; }));
  }

  /** Fecha límite a <dias> días desde hoy, como cuenta la organización. */
  mas(dias: number): string { return sumarDias(dias, this.habiles(), this.noHabiles()); }

  /** ¿La fecha cae en un día no hábil? (solo si se cuenta en días hábiles). */
  inhabil(fecha: string | null | undefined): boolean { return !!fecha && this.habiles() && !esHabil(fecha, this.noHabiles()); }
}
