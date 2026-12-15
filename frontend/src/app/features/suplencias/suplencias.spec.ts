import { diaCorto } from '@core/suplencias.service';
import { diaLocal } from './suplencias';

describe('Suplencias', () => {
  it('arma la fecha local y la muestra en formato corto', () => {
    const base = new Date(2026, 11, 30, 23, 30);
    expect(diaLocal(0, base)).toBe('2026-12-30');
    expect(diaLocal(3, base)).toBe('2027-01-02');
    expect(diaCorto('2027-01-02')).toBe('02/01/2027');
  });
});
