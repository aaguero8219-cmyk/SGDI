import { describe, expect, it } from 'vitest';
import { aplicar, esquinasIniciales, homografia, ordenar, tamanoSalida } from './perspectiva';

describe('perspectiva', () => {
  it('la homografía lleva cada esquina a su par', () => {
    const de = [{ x: 0, y: 0 }, { x: 99, y: 0 }, { x: 99, y: 149 }, { x: 0, y: 149 }];
    const a = [{ x: 12, y: 30 }, { x: 410, y: 8 }, { x: 440, y: 590 }, { x: 25, y: 560 }];
    const h = homografia(de, a);
    de.forEach((p, i) => {
      const r = aplicar(h, p);
      expect(r.x).toBeCloseTo(a[i].x, 6);
      expect(r.y).toBeCloseTo(a[i].y, 6);
    });
  });

  it('con un rectángulo igual queda la identidad', () => {
    const q = [{ x: 0, y: 0 }, { x: 10, y: 0 }, { x: 10, y: 20 }, { x: 0, y: 20 }];
    const h = homografia(q, q);
    expect(aplicar(h, { x: 3, y: 7 })).toEqual({ x: expect.closeTo(3, 9), y: expect.closeTo(7, 9) });
  });

  it('rechaza esquinas alineadas', () => {
    const malo = [{ x: 0, y: 0 }, { x: 1, y: 1 }, { x: 2, y: 2 }, { x: 3, y: 3 }];
    expect(() => homografia(malo, malo)).toThrow();
  });

  it('el tamaño de salida respeta el lado más largo y el máximo', () => {
    expect(tamanoSalida([{ x: 0, y: 0 }, { x: 800, y: 0 }, { x: 800, y: 1000 }, { x: 0, y: 1000 }])).toEqual({ ancho: 800, alto: 1000 });
    expect(tamanoSalida([{ x: 0, y: 0 }, { x: 3000, y: 0 }, { x: 3000, y: 4000 }, { x: 0, y: 4000 }], 2000)).toEqual({ ancho: 1500, alto: 2000 });
  });

  it('ordena las esquinas aunque lleguen revueltas', () => {
    const [si, sd, id, ii] = ordenar([{ x: 90, y: 95 }, { x: 5, y: 8 }, { x: 10, y: 90 }, { x: 95, y: 3 }]);
    expect(si).toEqual({ x: 5, y: 8 });
    expect(sd).toEqual({ x: 95, y: 3 });
    expect(id).toEqual({ x: 90, y: 95 });
    expect(ii).toEqual({ x: 10, y: 90 });
  });

  it('propone esquinas dentro de la foto', () => {
    const e = esquinasIniciales(1000, 2000);
    expect(e[0]).toEqual({ x: 60, y: 120 });
    expect(e[2]).toEqual({ x: 940, y: 1880 });
  });
});
