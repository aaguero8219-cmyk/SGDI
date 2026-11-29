import { diferencias } from './diferencias';
import { claseVista } from './visor';

describe('diferencias', () => {
  it('marca líneas agregadas, quitadas e iguales', () => {
    const r = diferencias('uno\ndos\ntres', 'uno\ndos y medio\ntres\ncuatro');
    expect(r.lineas.map((l) => `${l.tipo[0]}:${l.texto}`)).toEqual(['i:uno', 'q:dos', 'a:dos y medio', 'i:tres', 'a:cuatro']);
    expect(r.recortado).toBe(false);
  });

  it('textos iguales no tienen cambios', () => {
    expect(diferencias('a\nb', 'a\nb').lineas.every((l) => l.tipo === 'igual')).toBe(true);
  });

  it('elige el visor según el tipo', () => {
    expect(claseVista('application/pdf', 'x.pdf')).toBe('pdf');
    expect(claseVista('image/png', 'x.png')).toBe('imagen');
    expect(claseVista('image/tiff', 'x.tif')).toBe('ninguna');
    expect(claseVista('text/plain', 'x.txt')).toBe('texto');
    expect(claseVista('application/zip', 'x.zip')).toBe('ninguna');
  });
});
