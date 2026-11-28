import { NOMBRE_ACTA, NOMBRE_FASE, clasePastillaFase } from './archivo';
import { fechaEnDias } from '../features/recepcion/distribuir';
import { partesResaltadas } from './produccion';

describe('archivo', () => {
  it('asigna una pastilla distinta a cada fase', () => {
    const clases = (['Gestion', 'Central', 'Historico', 'Eliminado'] as const).map(clasePastillaFase);
    expect(new Set(clases).size).toBe(4);
    expect(clasePastillaFase('Eliminado')).toBe('error');
  });

  it('nombra fases y actas en lenguaje de archivo', () => {
    expect(NOMBRE_FASE.Central).toBe('Archivo central');
    expect(NOMBRE_ACTA.Eliminacion).toBe('Eliminación');
  });

  it('calcula la fecha límite local a N días', () => {
    const hoy = new Date();
    const esperado = new Date(hoy.getFullYear(), hoy.getMonth(), hoy.getDate() + 5);
    const [a, m, d] = fechaEnDias(5).split('-').map(Number);
    expect(new Date(a, m - 1, d).getTime()).toBe(esperado.getTime());
  });

  it('separa las coincidencias resaltadas de la búsqueda', () => {
    expect(partesResaltadas('el «contrato» de «arrendamiento»')).toEqual([
      { texto: 'el ', marca: false }, { texto: 'contrato', marca: true }, { texto: ' de ', marca: false }, { texto: 'arrendamiento', marca: true },
    ]);
  });
});