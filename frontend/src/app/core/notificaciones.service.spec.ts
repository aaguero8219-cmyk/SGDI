import { TestBed } from '@angular/core/testing';
import { NotificacionesService } from './notificaciones.service';

describe('NotificacionesService', () => {
  it('muestra y cierra avisos', () => {
    const s = TestBed.inject(NotificacionesService);
    s.ok('Guardado');
    s.error('Falló');
    expect(s.avisos().map((a) => a.tipo)).toEqual(['ok', 'error']);
    s.cerrar(s.avisos()[0].id);
    expect(s.avisos().length).toBe(1);
  });

  it('conserva como máximo cuatro avisos a la vez', () => {
    const s = TestBed.inject(NotificacionesService);
    for (let i = 0; i < 6; i++) s.info(`aviso ${i}`);
    expect(s.avisos().length).toBe(4);
    expect(s.avisos().at(-1)?.texto).toBe('aviso 5');
  });
});
