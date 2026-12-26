import { partesPregunta } from './pregunta';

describe('partesPregunta', () => {
  it('separa la pregunta del detalle y usa el verbo en el botón', () => {
    const p = partesPregunta('¿Quitar «Ámbito»? Los valores se conservan.');
    expect(p.titulo).toBe('¿Quitar «Ámbito»?');
    expect(p.detalle).toBe('Los valores se conservan.');
    expect(p.aceptar).toBe('Quitar');
    expect(p.peligro).toBe(true);
  });

  it('con la pregunta al final, el resto es el detalle', () => {
    const p = partesPregunta('Se emite el acta para firma. ¿Continuar?');
    expect(p.titulo).toBe('¿Continuar?');
    expect(p.detalle).toBe('Se emite el acta para firma.');
    expect(p.aceptar).toBe('Continuar');
    expect(p.peligro).toBe(false);
  });

  it('no repite «Cancelar» en los dos botones', () => {
    const p = partesPregunta('¿Cancelar la cita?');
    expect(p.aceptar).toBe('Sí, cancelar');
    expect(p.descartar).toBe('Volver');
  });
});
