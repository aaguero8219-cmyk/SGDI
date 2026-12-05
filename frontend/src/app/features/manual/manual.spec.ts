import { fraseActual, frases, markdown, sinTildes } from './manual';

describe('manual', () => {
  it('parte el guion en frases', () => {
    expect(frases('Hola. ¿Cómo está? Bien!')).toEqual(['Hola.', '¿Cómo está?', 'Bien!']);
    expect(frases('Sin punto final')).toEqual(['Sin punto final']);
  });

  it('reparte el avance según la longitud de cada frase', () => {
    const l = ['aaaa', 'bbbbbbbbbbbb'];
    expect(fraseActual(l, 0)).toBe(0);
    expect(fraseActual(l, 0.2)).toBe(0);
    expect(fraseActual(l, 0.3)).toBe(1);
    expect(fraseActual(l, 1)).toBe(1);
  });

  it('convierte markdown simple y escapa el HTML', () => {
    expect(markdown('**Hola** <script>\n1. uno\n2. dos')).toBe('<p><b>Hola</b> &lt;script&gt;</p><ol><li>uno</li><li>dos</li></ol>');
    expect(markdown('- a\n- b')).toBe('<ul><li>a</li><li>b</li></ul>');
  });

  it('ignora tildes al buscar', () => expect(sinTildes('Préstamo ÁRBOL')).toBe('prestamo arbol'));
});
