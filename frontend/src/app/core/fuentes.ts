import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import type { FuenteSel, OpcionSel } from '@shared/selector';
import { filtrarOpciones } from '@shared/selector';
import { OpcionSerie, SeriesService } from './archivo';
import type { DocumentoLista, ExpedienteLista, OpcionExpediente } from './documentos';
import type { OpcionProductor } from './estructura';
import type { ElementoCatalogo, Pagina, Unidad } from './modelos';
import type { PersonaOpcion } from './produccion';

type Params = Record<string, string | number | boolean>;

/** Qué guarda el selector: el id (por defecto) o el código visible (DOC-…, EXP-…). */
type Valor = 'id' | 'codigo';

export interface FiltroFuenteDocumentos {
  valor?: Valor;
  expedienteId?: string;
  /** true: solo los que no están en un expediente. */
  sueltos?: boolean;
  /** Solo registrados (no anulados ni eliminados). Por defecto sí. */
  vigentes?: boolean;
  /** Ids que no se ofrecen (por ejemplo, el propio documento). */
  excluir?: () => readonly string[];
  /** No ofrece los que ya están en este expediente. */
  excluirExpediente?: () => string;
  /** Filtros extra de /api/documentos (tipo, nivel, fase…). */
  extra?: Params;
  /** Nivel mínimo de acceso que la persona debe tener (p. ej. «Administrar» para moverlos). */
  acceso?: 'Editar' | 'Administrar';
}

export interface FiltroFuenteExpedientes {
  valor?: Valor;
  estado?: 'Abierto' | 'Cerrado';
  fase?: string;
  excluir?: () => readonly string[];
  /** Filtros extra de /api/expedientes (serie, area, proceso, bloqueo…). */
  extra?: Params;
}

/** Opción de selector a partir de las listas que ya devuelve la API. */
export const opcionDe = {
  expediente: (e: OpcionExpediente | ExpedienteLista, valor: Valor = 'id'): OpcionSel => ({
    id: valor === 'codigo' ? e.codigo : e.id, codigo: e.codigo, etiqueta: e.titulo, icono: 'folder-open',
    detalle: 'estado' in e ? [e.serie, e.unidad, e.estado === 'Cerrado' ? 'Cerrado' : null, e.documentos + ' doc.'].filter(Boolean).join(' · ') : e.nivelAcceso,
  }),
  documento: (d: DocumentoLista, valor: Valor = 'id'): OpcionSel => ({
    id: valor === 'codigo' ? d.codigo : d.id, codigo: d.codigo, etiqueta: d.titulo, icono: 'file-text',
    detalle: [d.tipoDocumental, d.expediente ? 'en ' + d.expediente : 'suelto', d.estado !== 'Registrado' ? d.estado : null].filter(Boolean).join(' · '),
  }),
  persona: (p: PersonaOpcion): OpcionSel => ({ id: p.id, etiqueta: p.nombre, detalle: [p.cargo, p.unidad].filter(Boolean).join(' · ') || null, icono: 'circle-user' }),
  unidad: (u: Unidad): OpcionSel => ({ id: u.id, codigo: u.codigo, etiqueta: u.nombre, icono: 'building-2' }),
  /** Serie o subserie; el valor es su código. */
  serie: (x: OpcionSerie): OpcionSel => ({ id: x.codigo, codigo: x.codigo, etiqueta: x.nombre, detalle: x.ruta, icono: 'folder-tree' }),
  /** Área o proceso de la estructura: se muestra la ruta completa para distinguir nombres repetidos. */
  nodo: (n: OpcionProductor): OpcionSel => {
    const partes = n.ruta.split(' › ');
    return { id: n.id, codigo: n.codigo, etiqueta: partes[partes.length - 1] || n.ruta, detalle: partes.length > 1 ? partes.slice(0, -1).join(' › ') : null, icono: 'network' };
  },
  /** Elemento de un catálogo; el valor es su código. */
  catalogo: (c: ElementoCatalogo): OpcionSel => ({ id: c.codigo, codigo: c.codigo, etiqueta: c.nombre, detalle: c.descripcion }),
};

/** Series agrupadas: primero las que produce el área o proceso elegido, marcadas como tales. */
export function opcionesSeries(agr: { propias: readonly OpcionSerie[]; otras: readonly OpcionSerie[] }): OpcionSel[] {
  return [
    ...agr.propias.map((x) => ({ ...opcionDe.serie(x), detalle: 'De este productor · ' + x.ruta, icono: 'badge-check' })),
    ...agr.otras.map(opcionDe.serie),
  ];
}

/** «A,B, C» → ['A','B','C'] (para listas guardadas como texto separado por comas). */
export function listaComas(t: string | null | undefined): string[] {
  return (t ?? '').split(',').map((x) => x.trim()).filter(Boolean);
}

/** ['A','B'] → 'A,B'; vacío → null. */
export function unirComas(l: readonly string[]): string | null {
  return l.length ? l.join(',') : null;
}

/**
 * Fuentes de búsqueda para `app-selector`: documentos, expedientes, personas, unidades y series.
 * Las remotas consultan la API con el texto escrito y respetan los permisos de quien busca.
 */
@Injectable({ providedIn: 'root' })
export class FuentesService {
  private readonly http = inject(HttpClient);
  private readonly series = inject(SeriesService);
  private unidadesCache: Promise<Unidad[]> | null = null;

  /** Documentos que la persona puede ver, buscando por código, título, asunto, remitente o palabra clave. */
  documentos(f: FiltroFuenteDocumentos = {}): FuenteSel {
    const valor = f.valor ?? 'id';
    const base: Params = { tamano: 20, ...(f.vigentes !== false ? { estado: 'Registrado' } : {}), ...(f.expedienteId ? { expedienteId: f.expedienteId } : {}),
      ...(f.sueltos !== undefined ? { sueltos: f.sueltos } : {}), ...(f.extra ?? {}) };
    const lista = async (p: Params) => f.acceso
      ? await firstValueFrom(this.http.get<DocumentoLista[]>('/api/documentos/opciones', { params: { ...base, ...p, permiso: f.acceso,
          ...(f.excluirExpediente?.() ? { excluirExpediente: f.excluirExpediente() } : {}) } }))
      : (await firstValueFrom(this.http.get<Pagina<DocumentoLista>>('/api/documentos', { params: { ...base, ...p } }))).elementos;
    const quitar = (l: OpcionSel[]) => { const ex = new Set(f.excluir?.() ?? []); return l.filter((o) => !ex.has(o.id)); };
    return {
      buscar: async (t) => quitar((await lista(t ? { texto: t } : { orden: 'recientes' }))
        .filter((d) => !f.excluirExpediente || d.expedienteId !== f.excluirExpediente()).map((d) => opcionDe.documento(d, valor))),
      resolver: async (ids) => {
        const p: Params = { [valor === 'codigo' ? 'codigos' : 'ids']: ids.join(','), tamano: 200 };
        const r = await firstValueFrom(this.http.get<Pagina<DocumentoLista>>('/api/documentos', { params: p }));
        return r.elementos.map((d) => opcionDe.documento(d, valor));
      },
    };
  }

  /** Expedientes que la persona puede ver (por código, título o descripción). */
  expedientes(f: FiltroFuenteExpedientes = {}): FuenteSel {
    const valor = f.valor ?? 'id';
    const base: Params = { tamano: 20, ...(f.estado ? { estado: f.estado } : {}), ...(f.fase ? { fase: f.fase } : {}), ...(f.extra ?? {}) };
    const lista = async (p: Params) => (await firstValueFrom(this.http.get<Pagina<ExpedienteLista>>('/api/expedientes', { params: { ...base, ...p } }))).elementos;
    const quitar = (l: OpcionSel[]) => { const ex = new Set(f.excluir?.() ?? []); return l.filter((o) => !ex.has(o.id)); };
    return {
      buscar: async (t) => quitar((await lista(t ? { texto: t } : { orden: 'recientes' })).map((e) => opcionDe.expediente(e, valor))),
      resolver: async (ids) => {
        const p: Params = { [valor === 'codigo' ? 'codigos' : 'ids']: ids.join(','), tamano: 200 };
        // Lo ya elegido se muestra aunque ya no cumpla el filtro (p. ej. un expediente que se cerró).
        const r = await firstValueFrom(this.http.get<Pagina<ExpedienteLista>>('/api/expedientes', { params: p }));
        return r.elementos.map((e) => opcionDe.expediente(e, valor));
      },
    };
  }

  /** Personas activas (nombre o correo). Requiere poder ver documentos. */
  personas(): FuenteSel {
    interface Sujeto { tipo: string; id: string; nombre: string; detalle: string | null; }
    const buscar = async (t: string) => (await firstValueFrom(this.http.get<Sujeto[]>('/api/accesos/sujetos', { params: { texto: t } })))
      .filter((s) => s.tipo === 'Usuario').map((s): OpcionSel => ({ id: s.id, etiqueta: s.nombre, detalle: s.detalle, icono: 'circle-user' }));
    return { buscar, espera: 250 };
  }

  /** Unidades activas (lista local, se carga una vez). */
  unidades(): FuenteSel {
    const todas = async () => (await this.listaUnidades()).filter((u) => u.activa).map(opcionDe.unidad);
    return {
      buscar: async (t) => filtrarOpciones(await todas(), t),
      resolver: async (ids) => (await this.listaUnidades()).filter((u) => ids.includes(u.id)).map(opcionDe.unidad),
      espera: 0,
    };
  }

  /** Series y subseries activas del cuadro de clasificación; el valor es el código de la serie. */
  seriesDocumentales(): FuenteSel {
    const todas = async () => (await this.series.lista()).map((s): OpcionSel => ({ id: s.codigo, codigo: s.codigo, etiqueta: s.nombre, detalle: s.ruta, icono: 'folder-tree' }));
    return { buscar: async (t) => filtrarOpciones(await todas(), t), resolver: async (ids) => (await todas()).filter((o) => ids.includes(o.id)), espera: 0 };
  }

  private listaUnidades(): Promise<Unidad[]> {
    this.unidadesCache ??= firstValueFrom(this.http.get<Unidad[]>('/api/unidades')).catch((e) => { this.unidadesCache = null; throw e; });
    return this.unidadesCache;
  }
}
