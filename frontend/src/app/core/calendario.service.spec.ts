import { esHabil, sumarDias } from './calendario.service';

describe('calendario de plazos', () => {
  const feriados = [{ fecha: '2026-12-25', anual: true }, { fecha: '2026-12-31', anual: false }];
  // Martes 22 de diciembre de 2026.
  const martes = new Date(2026, 11, 22);

  it('salta fines de semana y feriados en días hábiles', () => {
    expect(sumarDias(3, true, feriados, martes)).toBe('2026-12-28'); // mié 23, jue 24, (vie 25 feriado), lun 28
    expect(sumarDias(3, false, feriados, martes)).toBe('2026-12-25');
  });

  it('reconoce los días no hábiles, anuales incluidos', () => {
    expect(esHabil('2027-12-25', feriados)).toBe(false);
    expect(esHabil('2026-12-26', feriados)).toBe(false);
    expect(esHabil('2026-12-30', feriados)).toBe(true);
    expect(esHabil('2026-12-31', feriados)).toBe(false);
  });
});
