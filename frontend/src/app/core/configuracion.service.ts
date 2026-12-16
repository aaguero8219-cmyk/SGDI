import { DOCUMENT } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

interface ConfiguracionPublica { parametros: Record<string, string | null>; version: string; }

export type Tema = 'sistema' | 'claro' | 'oscuro';

/**
 * Parámetros públicos (marca, colores, formatos) que la empresa define en Parametrización.
 * Nada de esto está fijo en el código: cambia sin desplegar.
 */
@Injectable({ providedIn: 'root' })
export class ConfiguracionService {
  private readonly http = inject(HttpClient);
  private readonly doc = inject(DOCUMENT);

  readonly parametros = signal<Record<string, string | null>>({});
  readonly version = signal('');
  readonly nombreSistema = computed(() => this.parametros()['sistema.nombre'] ?? 'SGDI');
  readonly empresa = computed(() => this.parametros()['sistema.empresa'] ?? 'Empresa');
  readonly lema = computed(() => this.parametros()['sistema.lema'] ?? 'Sistema de Gestión Documental');
  readonly logo = computed(() => this.parametros()['marca.logo_url'] || null);
  readonly filasPorPagina = computed(() => Number(this.parametros()['interfaz.filas_por_pagina'] ?? 25));
  readonly formatoFecha = computed(() => this.parametros()['interfaz.formato_fecha'] ?? 'dd/MM/yyyy');
  readonly minutosInactividad = computed(() => Number(this.parametros()['seguridad.sesion.minutos_inactividad'] ?? 30));
  readonly zonaHoraria = computed(() => this.parametros()['sistema.zona_horaria'] ?? 'America/Costa_Rica');
  readonly citas = computed(() => this.parametros()['citas.habilitadas'] === 'true');
  readonly firmaDigital = computed(() => this.parametros()['firma_digital.habilitada'] === 'true');
  readonly ingresoFirmaDigital = computed(() => this.parametros()['firma_digital.ingreso'] === 'true');
  readonly firmaRemota = computed(() => this.parametros()['firma_digital.remota'] === 'true');
  readonly firmaRubrica = computed(() => this.parametros()['firma_digital.rubrica_firma'] === 'true');
  readonly ingresoRubrica = computed(() => this.parametros()['firma_digital.rubrica_ingreso'] === 'true');
  readonly soloFirmaDigital = computed(() => this.parametros()['seguridad.ingreso_solo_firma_digital'] === 'true');

  readonly tema = signal<Tema>('sistema');

  /** Valor de un parámetro público cualquiera (los marcados «público» en Parametrización). */
  parametro(clave: string): string | null {
    return this.parametros()[clave] ?? null;
  }

  /** Vuelve a leer la configuración pública y aplica los colores si cambiaron (otra persona los editó en Parámetros). */
  async refrescar(): Promise<void> {
    try {
      const c = await firstValueFrom(this.http.get<ConfiguracionPublica>('/api/publico/configuracion'));
      if (JSON.stringify(c.parametros) === JSON.stringify(this.parametros())) return;
      this.parametros.set(c.parametros);
      this.doc.title = `${this.nombreSistema()} · ${this.empresa()}`;
      this.aplicarColores();
    } catch { /* sin conexión: se conserva lo aplicado */ }
  }

  async cargar(): Promise<void> {
    try {
      const c = await firstValueFrom(this.http.get<ConfiguracionPublica>('/api/publico/configuracion'));
      this.parametros.set(c.parametros);
      this.version.set(c.version);
    } catch {
      /* sin conexión: se usan los valores por defecto */
    }
    this.doc.title = `${this.nombreSistema()} · ${this.empresa()}`;
    this.aplicarColores();
    let guardado: string | null = null;
    try { guardado = localStorage.getItem('sgdi.tema'); } catch { /* almacenamiento bloqueado */ }
    this.aplicarTema((guardado as Tema | null) ?? (this.parametros()['marca.tema'] as Tema | undefined) ?? 'sistema', false);
  }

  aplicarTema(tema: Tema, guardar = true): void {
    this.tema.set(tema);
    const raiz = this.doc.documentElement;
    if (tema === 'sistema') raiz.removeAttribute('data-theme');
    else raiz.setAttribute('data-theme', tema === 'oscuro' ? 'dark' : 'light');
    if (guardar) try { localStorage.setItem('sgdi.tema', tema); } catch { /* sin almacenamiento */ }
  }

  /**
   * Paleta parametrizable (Parametrización › Apariencia). Solo se guardan los colores base; los tonos derivados (realces,
   * bordes, textos secundarios, fondos de estado, colores del menú) se calculan aquí con color-mix, así que al cambiar un
   * color en Parámetros todo el sistema se ajusta en el acto. El texto sobre el color primario se elige blanco u oscuro
   * según su luminancia. El tema oscuro conserva sus fondos accesibles y toma el primario aclarado.
   */
  aplicarColores(previa: Record<string, string> = {}): void {
    const p: Record<string, string | null> = { ...this.parametros(), ...previa };
    const c = (k: string, d: string) => (/^#[0-9a-fA-F]{6}$/.test(p[k] ?? '') ? p[k]! : d);
    const primario = c('marca.color_primario', '#1e4fd8'), acento = c('marca.color_secundario', '#6d4bd8'), inst = c('marca.color_marino', '#0b1f4b');
    const menuFondo = c('marca.color_menu_fondo', '#f7f8fb'), menuTexto = c('marca.color_menu_texto', '#3e4f70');
    const fondo = c('marca.color_fondo', '#f3f6fb'), sup = c('marca.color_superficie', '#ffffff');
    const ok = c('marca.color_exito', '#126f50'), aviso = c('marca.color_advertencia', '#945204'), error = c('marca.color_error', '#b03030');
    const mezcla = (a: string, pct: number, b: string) => `color-mix(in srgb, ${a} ${pct}%, ${b})`;
    const sobrePrimario = ConfiguracionService.contraste('#ffffff', primario) >= 4.5 ? '#ffffff' : '#0b1220';
    const claro = [
      `--azul:${primario}`, `--oro:${acento}`, `--oro-texto:${acento}`, `--marino:${inst}`, `--texto:${inst}`, `--titulo:${inst}`,
      `--texto-suave:${mezcla(inst, 78, sup)}`, `--texto-tenue:${mezcla(inst, 64, sup)}`, `--icono:${mezcla(inst, 45, sup)}`,
      `--niebla:${fondo}`, `--blanco:${sup}`, `--sup-2:${mezcla(inst, 6, sup)}`, `--realce:${mezcla(primario, 11, sup)}`,
      `--borde-suave:${mezcla(inst, 9, sup)}`, `--borde:${mezcla(inst, 14, sup)}`, `--borde-campo:${mezcla(inst, 20, sup)}`, `--borde-control:${mezcla(inst, 52, sup)}`,
      `--ok:${ok}`, `--ok-fondo:${mezcla(ok, 11, sup)}`, `--aviso:${aviso}`, `--aviso-fondo:${mezcla(aviso, 12, sup)}`, `--error:${error}`, `--error-fondo:${mezcla(error, 10, sup)}`,
      `--lat-fondo:${menuFondo}`, `--lat-texto:${menuTexto}`, `--lat-tenue:${mezcla(menuTexto, 85, menuFondo)}`, `--lat-hover:${mezcla(menuTexto, 7, menuFondo)}`,
      `--lat-borde:${mezcla(menuTexto, 12, menuFondo)}`, `--lat-activo:${mezcla(primario, 12, menuFondo)}`,
      `--acento:linear-gradient(135deg,${primario} 0%,${acento} 160%)`, `--boton:linear-gradient(${primario},${primario})`, `--sobre-primario:${sobrePrimario}`,
      `--marca:linear-gradient(90deg,${inst} 0%,${primario} 45%,${acento} 100%)`,
    ].join(';');
    const oscuro = [
      `--azul:${mezcla(primario, 55, '#ffffff')}`, `--lat-activo:${mezcla(primario, 30, '#0e1629')}`, `--realce:${mezcla(primario, 28, '#121b30')}`,
      `--boton:linear-gradient(${primario},${primario})`, `--sobre-primario:${sobrePrimario}`, `--sobre-azul:#0b1220`, `--ok:${mezcla(ok, 45, '#ffffff')}`, `--aviso:${mezcla(aviso, 40, '#ffffff')}`, `--error:${mezcla(error, 45, '#ffffff')}`,
    ].join(';');
    let estilo = this.doc.getElementById('sgdi-marca') as HTMLStyleElement | null;
    if (!estilo) {
      estilo = this.doc.createElement('style');
      estilo.id = 'sgdi-marca';
      this.doc.head.appendChild(estilo);
    }
    estilo.textContent = `@media (prefers-color-scheme: light){:root:not([data-theme="dark"]){${claro}}} :root[data-theme="light"]{${claro}}`
      + ` @media (prefers-color-scheme: dark){:root:not([data-theme="light"]){${oscuro}}} :root[data-theme="dark"]{${oscuro}}`;
  }

  /** Razón de contraste WCAG entre dos colores #RRGGBB (1 a 21). */
  static contraste(a: string, b: string): number {
    const lum = (h: string) => {
      const [r, g, bl] = [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16) / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
      return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
    };
    const [x, y] = [lum(a), lum(b)].sort((m, n) => n - m);
    return (x + 0.05) / (y + 0.05);
  }
}
