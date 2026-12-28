import { Usuarios } from './usuarios';

describe('carga masiva de cédulas', () => {
  it('lee columnas pegadas desde Excel y omite la fila de títulos', () => {
    expect(Usuarios.leerFilas('Usuario\tCédula\njperez\t1-1234-0567\n\nmaria@x.cr\t206540321\n')).toEqual([
      { usuario: 'jperez', identificacion: '1-1234-0567' },
      { usuario: 'maria@x.cr', identificacion: '206540321' },
    ]);
  });

  it('acepta CSV con punto y coma o coma y comillas', () => {
    expect(Usuarios.leerFilas('"ana";"102340567"\r\nluis,305550111')).toEqual([
      { usuario: 'ana', identificacion: '102340567' },
      { usuario: 'luis', identificacion: '305550111' },
    ]);
  });
});
