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

  /** Los colores de marca solo se aplican al tema claro; el oscuro conserva su paleta accesible. */
  aplicarColores(): void {
    const p = this.parametros();
    const azul = p['marca.color_primario'], oro = p['marca.color_secundario'], marino = p['marca.color_marino'];
    if (!azul && !oro && !marino) return;
    const reglas = [
      marino && `--marino:${marino};--texto:${marino}`,
      azul && `--azul:${azul};--acento:linear-gradient(135deg,${azul} 0%,${oro ?? azul} 160%)`,
      oro && `--oro:${oro};--oro-texto:${oro}`,
      azul && marino && `--boton:linear-gradient(135deg,${marino} 0%,${azul} 130%);--marca:linear-gradient(90deg,${marino} 0%,${azul} 45%,${oro ?? azul} 100%)`,
    ].filter(Boolean).join(';');
    let estilo = this.doc.getElementById('sgdi-marca') as HTMLStyleElement | null;
    if (!estilo) {
      estilo = this.doc.createElement('style');
      estilo.id = 'sgdi-marca';
      this.doc.head.appendChild(estilo);
    }
    estilo.textContent = `@media (prefers-color-scheme: light){:root:not([data-theme="dark"]){${reglas}}} :root[data-theme="light"]{${reglas}}`;
  }
}
